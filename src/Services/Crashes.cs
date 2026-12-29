using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Isola.App;
using Connection = Windows.Networking.Connectivity.NetworkInformation;

namespace Isola.Services;

/// <summary>
/// Crash reports, sent to the hub by themselves unless Settings -> About says not to. A run leaves a note while it's
/// going and takes it back when it ends as it should; the next start looks at what's left:
///
/// - an error of Isola's own was written down as it happened (<see cref="Note"/>);
/// - a crash outside Isola's code (a graphics driver, a fail-fast) or a hang Windows closed shows in the exit code,
///   which the watcher saw (<see cref="Saw"/>), and in Windows' event log, which says where;
/// - an antivirus shows in the exit code and in Microsoft Defender's log.
///
/// Anything else left behind is a run that was ended: Task Manager, setup, the power cut. Not a crash, so nothing is
/// sent. Windows' logs are only ever looked at after a run that ended without a word.
/// </summary>
public sealed partial class Crashes
{
    public const string Endpoint = "https://hub.scriptily.workers.dev/crashes";
    public const int WhatMax = 160, PlaceMax = 200, DetailMax = 8000, PerDay = 5, MostWaiting = 5;

    /// <summary>What went wrong: "crash", "hang" (stopped responding, closed by Windows) or "blocked" (an antivirus).</summary>
    public sealed record Found(string Kind, string What, string Place, string Detail, DateTime At);
    /// <summary>The run before this one, which didn't end as it should.</summary>
    public sealed record Left(DateTime Started, int Pid, string Version, uint? Code, DateTime? Ended, Found Noted, string Said = null)
    {
        /// <summary>How long it had run, when that's known.</summary>
        public TimeSpan? Ran(DateTime? at) => Started != default && (at ?? Ended) is { } end && end >= Started ? end - Started : null;
    }

    // ---- what a run leaves behind: plain files, written by a program that's going down ----------------------

    static string Running(string dir) => Path.Combine(dir, "running.txt");
    static string EndedFile(string dir) => Path.Combine(dir, "ended.txt");
    static string Noted(string dir) => Path.Combine(dir, "crash.txt");
    static string SaidFile(string dir) => Path.Combine(dir, "stderr.txt");

    /// <summary>This run has begun: what the last one left (null when it ended as it should), and a note that this one is going.</summary>
    public static Left Begin(string dir, string version, DateTime now)
    {
        Left left = null;
        try { left = Read(dir); } catch (Exception ex) { Log.W("crash", "couldn't read how the last run ended: " + ex.Message); }
        try
        {
            File.Delete(EndedFile(dir)); File.Delete(Noted(dir)); File.Delete(SaidFile(dir));
            File.WriteAllText(Running(dir), string.Join('\t', Iso(now), Environment.ProcessId, version));
        }
        catch (Exception ex) { Log.W("crash", "couldn't note that this run began: " + ex.Message); }
        return left;
    }

    /// <summary>This run ends as it should: a quit, a restart, an update, Windows shutting down.</summary>
    public static void End(string dir) { try { File.Delete(Running(dir)); File.Delete(SaidFile(dir)); } catch { } }

    static Microsoft.Win32.SafeHandles.SafeFileHandle said;
    /// <summary>
    /// What .NET prints as it goes down is kept in a file: a window program has nowhere to print. For an access
    /// violation in Isola's own code that's the only thing that says where it was. .NET stops the program itself then,
    /// so for Windows every one of them happened at the same spot, .NET's own.
    /// </summary>
    public static void Listen(string dir)
    {
        try
        {
            said?.Dispose();
            said = File.OpenHandle(SaidFile(dir), FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            Native.Win32.SetStdHandle(Native.Win32.STD_ERROR_HANDLE, said.DangerousGetHandle());
        }
        catch (Exception ex) { Log.W("crash", "couldn't keep what .NET says in a crash: " + ex.Message); }
    }

    /// <summary>An error nothing caught, written down before it takes Isola with it.</summary>
    public static void Note(string dir, Exception ex, DateTime now)
    {
        try
        {
            var o = new JsonObject { ["What"] = ex == null ? "Unknown error" : Innermost(ex).GetType().Name, ["Place"] = PlaceOf(ex), ["Detail"] = ex == null ? null : Cut(Log.Scrub(Log.Describe(ex)), DetailMax), ["At"] = Iso(now) };
            File.WriteAllText(Noted(dir), o.ToJsonString());
        }
        catch { }
    }

    /// <summary>The watcher saw how the run ended. Nothing for one that quit.</summary>
    public static void Saw(string dir, int pid, uint code, DateTime now)
    {
        if (code == 0) return;
        try { File.WriteAllText(EndedFile(dir), string.Join('\t', pid, code.ToString("X8"), Iso(now))); } catch { }
    }

    static Left Read(string dir)
    {
        Found noted = null;
        if (File.Exists(Noted(dir)) && JsonNode.Parse(File.ReadAllText(Noted(dir))) is JsonObject o)
            noted = new("crash", (string)o["What"], (string)o["Place"], (string)o["Detail"], When((string)o["At"]));
        if (!File.Exists(Running(dir))) return noted == null ? null : new(default, 0, null, null, null, noted);
        var run = File.ReadAllText(Running(dir)).Split('\t');
        int pid = run.Length > 1 && int.TryParse(run[1], out int p) ? p : 0;
        uint? code = null; DateTime? ended = null;
        if (File.Exists(EndedFile(dir)) && File.ReadAllText(EndedFile(dir)).Split('\t') is { Length: 3 } e && e[0] == pid.ToString(CultureInfo.InvariantCulture)
            && uint.TryParse(e[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint c)) { code = c; ended = When(e[2]); }
        string words = null;
        try { if (File.Exists(SaidFile(dir))) { using var r = new StreamReader(new FileStream(SaidFile(dir), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)); words = Cut(r.ReadToEnd(), 4 * DetailMax); } } catch { }
        return new(When(run[0]), pid, run.Length > 2 ? run[2] : null, code, ended, noted, words);
    }

    static string Iso(DateTime utc) => utc.ToString("o", CultureInfo.InvariantCulture);
    static DateTime When(string s) => DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t) ? t.ToUniversalTime() : default;
    static string Cut(string s, int most) => s == null || s.Length <= most ? s : s[..most];
    static Exception Innermost(Exception ex) { while (ex.InnerException != null) ex = ex.InnerException; return ex; }

    /// <summary>
    /// Where in Isola it happened: its own method nearest the error, without arguments, offsets or the numbers a
    /// compiler gives lambdas, so the same crash reads the same in every build.
    /// </summary>
    internal static string PlaceOf(Exception ex)
    {
        for (var e = ex == null ? null : Innermost(ex); e != null; e = e == ex ? null : ex)
        {
            if (PlaceIn(e.StackTrace) is { } at) return at;
        }
        return null;
    }
    static string PlaceIn(string stack)
    {
        var frames = (stack ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("at ", StringComparison.Ordinal)).Select(l => l[3..]).ToList();
        return (frames.FirstOrDefault(f => f.StartsWith("Isola.", StringComparison.Ordinal)) ?? frames.FirstOrDefault(f => !StoppingRx().IsMatch(f))) is { } at ? Cut(Method(at), PlaceMax) : null;
    }
    // .NET's own steps on its way down, the same in every crash
    [GeneratedRegex(@"^System\.(?:RuntimeExceptionHelpers|Runtime\.EH|Environment)\.")] private static partial Regex StoppingRx();
    internal static string Method(string frame)
    {
        int args = frame.IndexOf('(');
        string s = args > 0 ? frame[..args] : frame;
        s = LocalRx().Replace(s, "$1.$2");
        s = LambdaRx().Replace(s, "$1");
        return ClosureRx().Replace(s, "");
    }
    [GeneratedRegex(@"<(\w+)>g__(\w+)\|[\d_]+")] private static partial Regex LocalRx();
    [GeneratedRegex(@"<(\w+)>[bd]__[\d_]+(?:`\d+)?(?:\.MoveNext)?")] private static partial Regex LambdaRx();
    [GeneratedRegex(@"[.+]<>c(?:__DisplayClass[\d_]+)?(?:`\d+)?")] private static partial Regex ClosureRx();

    // ---- what it was ---------------------------------------------------------------------------------------

    /// <summary>The events of one of Windows' logs that match (tests put their own here).</summary>
    internal Func<string, string, IReadOnlyList<string>> Events = (log, query) => Native.EventLogs.Read(log, query);
    /// <summary>Isola's own exe, as Defender would name it.</summary>
    internal string Exe = Environment.ProcessPath ?? "Isola.exe";

    const uint Hung = 0xCFFFFFFF;
    static bool Antivirus(uint code) => code is 0xC0000906 or 0xC0000907;
    /// <summary>
    /// An exit code that means the program failed rather than was ended: a Windows exception (0xC...) or .NET's
    /// unhandled one. Not Ctrl+C, a sign-out catching it mid-start, or an antivirus.
    /// </summary>
    public static bool IsCrash(uint code) =>
        code == 0xE0434352 || (code & 0xF0000000) == 0xC0000000 && code is not (0xC000013A or 0xC000026B) && !Antivirus(code);

    /// <summary>Why the last run ended, or null when it was ended on purpose or nobody can say.</summary>
    internal Found Judge(Left left)
    {
        if (left.Noted is { } n && n.At >= left.Started) return n;
        if (left.Started == default) return null;
        if (left.Code is { } code)
        {
            if (code == Hung) return new("hang", "Stopped responding", "Closed by Windows", null, left.Ended.Value);
            if (IsCrash(code)) return Worded(FromWindows(left) ?? new("crash", Name(code), null, null, left.Ended.Value), left.Said);
            return FromDefender(left.Started, left.Pid) ?? (Antivirus(code) ? new("blocked", "Stopped by an antivirus", Path.GetFileName(Exe), $"Exit code 0x{code:X8}", left.Ended.Value) : null);
        }
        // nobody saw it end: it went down in its first seconds, before the watcher, or the watcher went too
        return Worded(FromWindows(left), left.Said) ?? FromDefender(left.Started, left.Pid);
    }

    /// <summary>The crash with what .NET said about it, when it did: the code it was in instead of a number.</summary>
    static Found Worded(Found f, string said)
    {
        if (f is not { Kind: "crash" } || PlaceIn(said) is not { } place) return f;
        return f with { What = said.Contains("Access Violation:", StringComparison.Ordinal) ? Name(0xC0000005) : f.What, Place = place, Detail = Cut(said.Replace("\r", "").Trim(), DetailMax) };
    }

    static string Since(DateTime utc) => utc.AddSeconds(-2).ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);

    /// <summary>What Windows wrote down when the run crashed or hung (Application Error, Application Hang).</summary>
    Found FromWindows(Left left)
    {
        foreach (var x in Look("Application", $"*[System[Provider[@Name='Application Error' or @Name='Application Hang'] and (EventID=1000 or EventID=1002) and TimeCreated[@SystemTime>='{Since(left.Started)}']]]"))
        {
            var (id, at, data) = x;
            var v = data.Select(d => d.value).ToList();
            string At(int i) => i < v.Count ? v[i] : "";
            if (id == "1002") { if (Hex(At(2)) == (ulong)left.Pid) return new("hang", "Stopped responding", "Closed by Windows", null, at); continue; }
            if (v.Count < 9 || Hex(At(8)) != (ulong)left.Pid) continue;
            string module = At(3); ulong offset = Hex(At(7)) ?? 0;
            bool own = string.Equals(module, Path.GetFileName(Exe), StringComparison.OrdinalIgnoreCase);
            // an address in Isola's own exe is the place itself; in another module it moves with every version of it
            return new("crash", Name((uint)(Hex(At(6)) ?? 0)), Cut(own ? $"{module}+0x{offset:X} ({left.Version})" : module, PlaceMax),
                $"Windows reported the crash in {module} v{At(4)}, offset 0x{offset:X}.", at);
        }
        return null;
    }

    /// <summary>What Microsoft Defender did to Isola since then: its own files, or the run itself.</summary>
    Found FromDefender(DateTime since, int pid = 0)
    {
        foreach (var (_, at, data) in Look("Microsoft-Windows-Windows Defender/Operational", $"*[System[(EventID=1116 or EventID=1117) and TimeCreated[@SystemTime>='{Since(since)}']]]"))
        {
            string Of(params string[] names) => names.Select(n => data.FirstOrDefault(d => d.name == n).value).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s));
            string path = Of("Path") ?? "", file = null;
            if (OwnFileRx().Match(path) is { Success: true } m) file = m.Groups[1].Value + ".exe";
            else if (path.Contains(Exe, StringComparison.OrdinalIgnoreCase) || pid != 0 && Regex.IsMatch(path, $@"pid:{pid}\b")) file = Path.GetFileName(Exe);
            if (file == null) continue;
            return new("blocked", Cut(Of("Threat Name") ?? "Unnamed threat", WhatMax), file,
                $"Microsoft Defender: {Of("Action Name") ?? "detected"}\nSignatures {(VersionRx().Match(Of("Security intelligence Version", "Signature Version") ?? "") is { Success: true } s ? "v" + s.Value : "unknown")}", at);
        }
        return null;
    }
    // versions are written with a v: four numbers alone read as an address, and those are taken out
    [GeneratedRegex(@"\d+(?:\.\d+){3}")] private static partial Regex VersionRx();
    // Isola.exe and IsolaSetup.exe wherever they are; a download's version isn't part of the name (IsolaSetup-1.24.exe)
    [GeneratedRegex(@"[\\/](Isola(?:Setup)?)(?:-[\w.]+?)?(?: \(\d+\))?\.exe\b", RegexOptions.IgnoreCase)] private static partial Regex OwnFileRx();

    IEnumerable<(string id, DateTime at, List<(string name, string value)> data)> Look(string log, string query)
    {
        IReadOnlyList<string> found;
        try { found = Events(log, query); } catch (Exception ex) { Log.W("crash", $"couldn't read {log}: {ex.Message}"); yield break; }
        foreach (var xml in found)
        {
            XElement e;
            try { e = XElement.Parse(xml); } catch { continue; }
            var sys = e.Elements().FirstOrDefault(x => x.Name.LocalName == "System");
            string Sys(string n) => sys?.Elements().FirstOrDefault(x => x.Name.LocalName == n)?.Value;
            var at = When(sys?.Elements().FirstOrDefault(x => x.Name.LocalName == "TimeCreated")?.Attribute("SystemTime")?.Value);
            yield return (Sys("EventID"), at, e.Elements().Where(x => x.Name.LocalName == "EventData").Elements().Select(d => ((string)d.Attribute("Name") ?? "", d.Value.Trim())).ToList());
        }
    }
    static ulong? Hex(string s) => ulong.TryParse(s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? s[2..] : s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong v) ? v : null;

    internal static string Name(uint code) => (code switch
    {
        0xC0000005 => "Access violation", 0xC0000409 => "Fail-fast", 0xC00000FD => "Stack overflow", 0xC0000374 => "Heap corruption",
        0xC0000006 => "Page couldn't be read", 0xC000001D => "Illegal instruction", 0xC0000094 => "Division by zero", 0xC0000017 => "Out of memory",
        0xC06D007E => "Missing module", 0xC06D007F => "Missing function", 0xC0000142 => "Couldn't start", 0xE0434352 => ".NET error", _ => "Crash",
    }) + $" (0x{code:X8})";

    // ---- nothing personal in it ----------------------------------------------------------------------------

    /// <summary>
    /// The log of the run that crashed and nothing before it, for a report nobody looked over first: besides what
    /// feedback takes out (Feedback.Redact), file paths go whole, and so does anything an error or warning quotes,
    /// which can be a file, a title or something typed.
    /// </summary>
    internal static string Clean(string log)
    {
        if (string.IsNullOrEmpty(log)) return "";
        var sb = new StringBuilder(log.Length);
        bool error = false;
        foreach (var line in log.Replace("\r", "").Split('\n'))
        {
            if (LineRx().Match(line) is { Success: true } m) error = m.Groups[1].Value is "ERR" or "WRN";   // the lines under one (a stack) are its own
            string s = PathRx().Replace(line, "<path>");
            sb.Append(error ? Unquoted(s) : s).Append('\n');
        }
        return sb.ToString().TrimEnd('\n');
    }
    internal static string Unquoted(string s) => QuoteRx().Replace(s, m => m.Value[0] + "…" + m.Value[^1]);
    [GeneratedRegex(@"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{3} (DBG|INF|WRN|ERR) ")] private static partial Regex LineRx();
    // 'quoted', "quoted", but not from one apostrophe to the next (couldn't ... isn't)
    [GeneratedRegex(@"(?<![\p{L}\p{N}])'[^'\n]+'(?![\p{L}\p{N}])|""[^""\n]+""|[\u2018\u201C][^\u2019\u201D\n]+[\u2019\u201D]")] private static partial Regex QuoteRx();
    // a drive or a share (not \\.\DISPLAY1, a screen), up to where a log line would go on; Windows' and programs' own folders say something and give nothing away
    [GeneratedRegex(@"(?:\b[A-Za-z]:\\(?!Windows\\|Program Files)|%USERPROFILE%\\(?!AppData\\Local\\(?:Programs\\)?Isola)|(?<![\\\w])\\\\(?!\.\\DISPLAY)[\w.-]+\\)[^\r\n\t""'<>|·;,]*", RegexOptions.IgnoreCase)] private static partial Regex PathRx();

    /// <summary>The part of the log from the last start on.</summary>
    internal static string LastRun(string log)
    {
        var starts = StartRx().Matches(log ?? "");
        return starts.Count == 0 ? log ?? "" : log[starts[^1].Index..];
    }
    [GeneratedRegex(@"^\S+ \S+ INF \[app *\] Isola \S+ starting\b", RegexOptions.Multiline)] private static partial Regex StartRx();

    // ---- sending: kept (encrypted) until the hub has it ----------------------------------------------------

    readonly string file;
    readonly HttpClient http;
    readonly Func<DateTime> now;
    readonly object gate = new();
    readonly List<JsonObject> waiting = new();
    readonly List<(string key, DateTime at)> sent = new();
    /// <summary>The person has been told, once, that a report went and where to turn this off.</summary>
    public bool Told { get; private set; }
    /// <summary>The ID the hub answered with: this computer's from now on, in feedback too.</summary>
    public Action<string> Given;
    /// <summary>A report went, by kind.</summary>
    public event Action<string> Sent;
    internal int Waiting { get { lock (gate) return waiting.Count; } }

    public Crashes(string file, HttpMessageHandler handler = null, Func<DateTime> clock = null)
    {
        this.file = file;
        now = clock ?? (() => DateTime.UtcNow);
        http = handler == null ? new HttpClient() : new HttpClient(handler);
        http.Timeout = TimeSpan.FromSeconds(30);
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Isola-Crashes/1.0");
        Load();
    }

    /// <summary>
    /// Finds out why the last run ended and, if it was a crash, puts the report with the ones to send: what went
    /// wrong, that run's log and the computer's specs. False when there's nothing to say, or it was said today.
    /// </summary>
    public bool Report(Left left, string log, Func<string> specs, string version, bool store, IEnumerable<string> secrets = null)
    {
        var f = Judge(left);
        // Windows writes its own note of a crash a moment after the crash
        for (int i = 0; i < 4 && f is { Kind: "crash", Place: null, Detail: null }; i++) { Thread.Sleep(Patience); f = Judge(left); }
        if (f == null)
        {
            Log.I("crash", $"the last run didn't end by itself{(left.Code is { } c ? $" (exit 0x{c:X8})" : "")}, and it wasn't a crash: nothing to send");
            return false;
        }
        Log.W("crash", $"the last run ended with a {f.Kind}: {f.What}{(f.Place == null ? "" : " in " + f.Place)}");
        return Add(f, left.Version ?? version, left.Ran(f.At == default ? null : f.At), LastRun(log), specs, store, secrets);
    }
    internal int Patience = 700;

    /// <summary>An antivirus took a file of Isola's while it ran (the setup of an update).</summary>
    public bool Blocked(string name, string log, Func<string> specs, string version, bool store, IEnumerable<string> secrets = null) =>
        Add(FromDefender(now().AddMinutes(-10)) ?? new("blocked", "Stopped by an antivirus", name, null, now()), version, null, LastRun(log), specs, store, secrets);

    bool Add(Found f, string version, TimeSpan? ran, string log, Func<string> specs, bool store, IEnumerable<string> secrets)
    {
        string key = string.Join('|', f.Kind, f.What, f.Place, version);
        var t = now();
        lock (gate)
        {
            sent.RemoveAll(s => t - s.at >= TimeSpan.FromDays(1) || s.at > t);
            if (sent.Any(s => s.key == key)) { Log.I("crash", "already reported today"); return false; }
            if (sent.Count >= PerDay) { Log.I("crash", "enough reports for a day"); return false; }
        }
        string details = "";
        try { details = specs?.Invoke() ?? ""; } catch (Exception ex) { Log.W("crash", "couldn't describe the computer: " + ex.Message); }
        string user = Environment.UserName, pc = Environment.MachineName, profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var keep = secrets?.ToList();
        string Safe(string s) => s == null ? null : Feedback.Redact(Unquoted(PathRx().Replace(s, "<path>")), user, pc, profile, keep);
        var o = new JsonObject
        {
            ["app"] = "isola",
            // its own number, so one that's sent again (its answer lost on the way) is counted once
            ["id"] = Guid.NewGuid().ToString("N"),
            ["user"] = Feedback.MachineUser,
            ["verifier"] = Feedback.MachineVerifier,
            ["kind"] = f.Kind,
            ["what"] = Cut(f.What, WhatMax),
            ["place"] = f.Place,
            ["detail"] = Cut(Safe(f.Detail), DetailMax),
            ["version"] = version,
            ["windows"] = Environment.OSVersion.Version.ToString(),
            ["source"] = store ? "store" : "github",
            ["tz"] = Feedback.Offset(t),
            ["ran"] = ran is { } r ? (long)r.TotalSeconds : null,
            ["logs"] = Feedback.WithDetails(details, Clean(log), user, pc, profile, keep),
        };
        lock (gate)
        {
            sent.Add((key, t));
            waiting.Add(o);
            if (waiting.Count > MostWaiting) waiting.RemoveAt(0);
            Save();
        }
        return true;
    }

    readonly SemaphoreSlim sending = new(1, 1);
    /// <summary>Sends what's waiting; false when some of it still is (no connection, or the hub is down).</summary>
    public async Task<bool> SendAsync(string endpoint)
    {
        if (string.IsNullOrEmpty(endpoint)) return true;
        await sending.WaitAsync().ConfigureAwait(false);
        try { return await SendAll(endpoint).ConfigureAwait(false); }
        finally { sending.Release(); }
    }

    async Task<bool> SendAll(string endpoint)
    {
        while (true)
        {
            JsonObject o;
            lock (gate) o = waiting.FirstOrDefault();
            if (o == null) return true;
            string kind = (string)o["kind"];
            try
            {
                using var ask = Signed.Post(endpoint, o.ToJsonString());
                using var resp = await http.SendAsync(ask).ConfigureAwait(false);
                string text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                JsonObject answer = null;
                try { answer = JsonNode.Parse(text) as JsonObject; } catch (System.Text.Json.JsonException) { }
                // only the hub's own word counts: a page in between can answer anything
                if (answer == null || (int)resp.StatusCode >= 500) { Log.W("crash", $"the hub answered {(int)resp.StatusCode}; the report waits"); return false; }
                bool named = answer["user"] is JsonValue u && u.TryGetValue(out string id) && Feedback.ValidUserId(id);
                // "slow down" to a whole network isn't about this computer (that names it): it may go later
                if (resp.StatusCode == HttpStatusCode.TooManyRequests && !named) { Log.I("crash", "the hub is busy; the report waits"); return false; }
                if (named) Given?.Invoke((string)answer["user"]);
                lock (gate) { waiting.Remove(o); Save(); }
                if (resp.StatusCode is HttpStatusCode.OK or HttpStatusCode.Created) { Log.I("crash", "crash report sent"); Sent?.Invoke(kind); }
                else Log.W("crash", $"the hub didn't want the report ({(int)resp.StatusCode})");
            }
            catch (Exception ex) { Log.I("crash", "couldn't reach the hub; the report waits: " + ex.Message); return false; }
        }
    }

    /// <summary>How long after a try that failed the next one comes; the last goes on for as long as Isola runs, and the next start tries at once.</summary>
    internal TimeSpan[] Again = { TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(10), TimeSpan.FromHours(1), TimeSpan.FromHours(6) };
    /// <summary>Windows says a connection is back several times over, before it quite is.</summary>
    internal TimeSpan Settle = TimeSpan.FromSeconds(5);
    readonly SemaphoreSlim back = new(0, 1);
    int trying;
    /// <summary>The internet is back: what's waiting goes now, not at the next try.</summary>
    public void Online() { try { back.Release(); } catch (SemaphoreFullException) { } }

    /// <summary>
    /// Sends what's waiting, and goes on trying until it's gone: after a while, and as soon as the internet is back
    /// (<see cref="Online"/>). <paramref name="wanted"/> stops it when the setting goes off.
    /// </summary>
    public async Task Deliver(string endpoint, Func<bool> wanted)
    {
        if (await SendAsync(endpoint).ConfigureAwait(false) || Interlocked.Exchange(ref trying, 1) == 1) return;
        // connected to a router that has no internet doesn't count, and Windows says when that changes too
        void Changed(object _)
        {
            try { if (Connection.GetInternetConnectionProfile()?.GetNetworkConnectivityLevel() == Windows.Networking.Connectivity.NetworkConnectivityLevel.InternetAccess) Online(); }
            catch { }
        }
        try { Connection.NetworkStatusChanged += Changed; } catch (Exception ex) { Log.W("crash", "can't tell when the internet is back: " + ex.Message); }
        try
        {
            for (int i = 0; ; i++)
            {
                if (await back.WaitAsync(Again[Math.Min(i, Again.Length - 1)]).ConfigureAwait(false))
                {
                    await Task.Delay(Settle).ConfigureAwait(false);
                    back.Wait(0);   // the rest of the same news
                }
                if (!wanted() || await SendAsync(endpoint).ConfigureAwait(false)) return;
            }
        }
        finally
        {
            try { Connection.NetworkStatusChanged -= Changed; } catch { }
            Interlocked.Exchange(ref trying, 0);
        }
    }

    /// <summary>The setting is off: what was waiting isn't sent later either.</summary>
    public void Forget() { lock (gate) { if (waiting.Count == 0) return; waiting.Clear(); Save(); } }
    public void SetTold() { lock (gate) { Told = true; Save(); } }

    void Load()
    {
        try
        {
            if (Isola.Shared.Vault.ReadText(file) is not { } text || JsonNode.Parse(text) is not JsonObject o) return;
            Told = o["Told"] is JsonValue t && t.TryGetValue(out bool told) && told;
            if (o["Waiting"] is JsonArray w) foreach (var n in w) if (n is JsonObject r) waiting.Add((JsonObject)r.DeepClone());
            if (o["Sent"] is JsonArray s) foreach (var n in s) if (n is JsonObject r && (string)r["Key"] is { } k) sent.Add((k, When((string)r["At"])));
        }
        catch { }
    }
    void Save()
    {
        try
        {
            Isola.Shared.Vault.WriteText(file, new JsonObject
            {
                ["Told"] = Told,
                ["Waiting"] = new JsonArray(waiting.Select(w => w.DeepClone()).ToArray()),
                ["Sent"] = new JsonArray(sent.Select(s => (JsonNode)new JsonObject { ["Key"] = s.key, ["At"] = Iso(s.at) }).ToArray()),
            }.ToJsonString());
        }
        catch { }
    }
}
