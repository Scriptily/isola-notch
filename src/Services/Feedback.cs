using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Isola.Services;

public enum FeedbackKind { Feature, Bug }

/// <summary>
/// Feedback from Settings -> Feedback. It goes to the hub (the apps' service on
/// Cloudflare, its own project), which stores it privately: nothing in this
/// open source build can read feedback or get around the hub's limits.
///
/// The limits (one a day per person, never the same text twice) are checked
/// here first so the page can say so before anything is sent, and again by the
/// relay, which is what actually enforces them.
/// </summary>
public sealed partial class Feedback
{
    /// <summary>The hub's public intake (every app sends here); empty would make the page say feedback isn't available.</summary>
    public const string Endpoint = "https://hub.scriptily.workers.dev/feedback";

    public const int SubjectMax = 120, TextMin = 10, TextMax = 4000, LogMaxChars = 60_000;
    public static readonly TimeSpan Cooldown = TimeSpan.FromHours(24);

    readonly string stateFile;
    readonly HttpClient http;
    readonly Func<DateTime> now;
    DateTime? lastSent;
    readonly HashSet<string> sent = new();
    string assignedId;

    public Feedback(string stateFile, HttpMessageHandler handler = null, Func<DateTime> clock = null)
    {
        this.stateFile = stateFile;
        now = clock ?? (() => DateTime.UtcNow);
        http = handler == null ? new HttpClient() : new HttpClient(handler);
        http.Timeout = TimeSpan.FromSeconds(30);
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Isola-Feedback/1.0");
        Load();
    }

    // ---- who: a number made from this computer, never the computer's ID itself ----------

    // The keys are the same in every app on purpose: one machine is one person
    // across all of them, so a report in one app and a report in another can be
    // told apart from two people's.
    static ReadOnlySpan<byte> IdKey => "Scriptily device id v1"u8;
    static ReadOnlySpan<byte> VerifierKey => "Scriptily device verifier v1"u8;
    static readonly UInt128 IdLow = UInt128.Parse("1000000000000000"), IdSpan = UInt128.Parse("9000000000000000");   // 16-digit numbers: 10^15 .. 10^16 - 1

    /// <summary>How an ID is shown and copied: "@User" and its digits.</summary>
    public static string Handle(string id) => "@User" + id;

    /// <summary>
    /// Always 16 digits, the same every time on this machine and in every app:
    /// a one-way hash of Windows' machine GUID. The GUID never leaves the computer and
    /// the number can't be turned back into it (there is no decrypt). 9 x 10^15
    /// possible IDs is over a million for every person alive; the feedback
    /// hub makes "no two machines share one" certain (see <see cref="VerifierFrom"/>).
    /// </summary>
    public static string UserIdFrom(string hardwareId)
    {
        var h = HMACSHA256.HashData(IdKey, Norm(hardwareId));
        var v = new UInt128(BitConverter.ToUInt64(h, 8), BitConverter.ToUInt64(h, 0));
        return (IdLow + v % IdSpan).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// A second, independent hash of the same GUID. The hub knows each machine
    /// by it, so if another machine ever derived the same ID, it's given another
    /// free 16-digit one instead of sharing, and an ID once given is never given
    /// to anyone else.
    /// </summary>
    public static string VerifierFrom(string hardwareId) =>
        Convert.ToHexString(HMACSHA256.HashData(VerifierKey, Norm(hardwareId)), 0, 16).ToLowerInvariant();

    static byte[] Norm(string hardwareId) => Encoding.UTF8.GetBytes((hardwareId ?? "").Trim().ToLowerInvariant());

    public static bool ValidUserId(string id) => id != null && UserIdRx().IsMatch(id);
    [GeneratedRegex(@"^[1-9]\d{15}$")] private static partial Regex UserIdRx();

    /// <summary>The sender's UTC offset right now, "+03:00": the hub shows each report in its reader's time and its sender's.</summary>
    public static string Offset(DateTime utcNow, TimeZoneInfo zone = null)
    {
        var o = (zone ?? TimeZoneInfo.Local).GetUtcOffset(utcNow);
        return (o < TimeSpan.Zero ? "-" : "+") + o.Duration().ToString(@"hh\:mm", CultureInfo.InvariantCulture);
    }

    static string hardware;
    static string Hardware => hardware ??= HardwareId();
    /// <summary>Set by tests in place of this computer's GUID.</summary>
    internal static string HardwareOverride { set => hardware = value; }

    /// <summary>The ID the service gave this computer, once it has answered; until then the one this computer derives.</summary>
    public string UserId => assignedId ?? UserIdFrom(Hardware);

    /// <summary>Windows' machine GUID (set when Windows is installed); if it can't be read, a random one kept beside the settings.</summary>
    static string HardwareId()
    {
        try
        {
            using var k = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64).OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
            if (k?.GetValue("MachineGuid") is string g && g.Length > 0) return g;
        }
        catch { }
        string f = Path.Combine(App.Paths.Home, "feedback.id");
        try { if (Isola.Shared.Vault.ReadText(f) is { Length: > 0 } have) return have.Trim(); var id = Guid.NewGuid().ToString(); Isola.Shared.Vault.WriteText(f, id); return id; }
        catch { return Environment.MachineName + Environment.UserName; }
    }

    // ---- limits ----------------------------------------------------------------

    /// <summary>The same words with different capitals, spacing or punctuation count as the same feedback.</summary>
    public static string Fingerprint(string subject, string text)
    {
        string norm = NonWord().Replace(((subject ?? "") + " " + (text ?? "")).ToLowerInvariant(), " ").Trim();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(norm))).ToLowerInvariant();
    }
    [GeneratedRegex(@"[^\p{L}\p{N}]+")] private static partial Regex NonWord();

    /// <summary>How long until feedback can be sent again; zero when it can.</summary>
    public TimeSpan Wait => lastSent is DateTime t && now() - t < Cooldown ? Cooldown - (now() - t) : TimeSpan.Zero;

    /// <summary>Why this can't be sent (shown under the button), or null when it can.</summary>
    public string Problem(string subject, string text)
    {
        if (Wait > TimeSpan.Zero) return $"Thanks for your feedback. You can send more in {Span(Wait)}.";
        if (string.IsNullOrWhiteSpace(subject)) return "Add a subject.";
        if ((text ?? "").Trim().Length < TextMin) return "Describe it in a few more words.";
        if (sent.Contains(Fingerprint(subject, text))) return "You've already sent this.";
        return null;
    }

    public static string Span(TimeSpan t) =>
        t.TotalMinutes < 1 ? "a minute" : t.TotalHours < 1 ? $"{Math.Ceiling(t.TotalMinutes):0} min" : $"{(int)t.TotalHours} h {t.Minutes} min";

    void Load()
    {
        try
        {
            if (Isola.Shared.Vault.ReadText(stateFile) is not { } text) return;
            var o = JsonNode.Parse(text);
            if (DateTime.TryParse((string)o?["LastSent"], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t)) lastSent = t.ToUniversalTime();
            if (o?["Sent"] is JsonArray a) foreach (var h in a) if ((string)h is { Length: 64 } s) sent.Add(s);
            if ((string)o?["User"] is { } u && ValidUserId(u)) assignedId = u;
            if (o?["Reports"] is JsonArray r) foreach (var n in r) if (n?.GetValueKind() == System.Text.Json.JsonValueKind.Number) reports.Add((long)n);
            looked = o?["Looked"]?.GetValueKind() == System.Text.Json.JsonValueKind.True;
            if (o?["Told"] is JsonObject toldJson)
            {
                foreach (var (k, v) in toldJson) if (long.TryParse(k, out long num) && (string)v is { } st) told[num] = st;
            }
        }
        catch { }
    }

    void Save()
    {
        try
        {
            var o = new JsonObject
            {
                ["LastSent"] = lastSent?.ToString("o"),
                ["Sent"] = new JsonArray(sent.Select(s => (JsonNode)s).ToArray()),
                ["User"] = assignedId,
                ["Reports"] = new JsonArray(reports.Select(n => (JsonNode)n).ToArray()),
            };
            if (looked) o["Looked"] = true;
            if (told.Count > 0)
            {
                var t = new JsonObject();
                foreach (var (k, v) in told) t[k.ToString(CultureInfo.InvariantCulture)] = v;
                o["Told"] = t;
            }
            Isola.Shared.Vault.WriteText(stateFile, o.ToJsonString());
        }
        catch { }
    }

    // ---- logs: diagnostics without the person in them ------------------------

    /// <summary>
    /// The computer's details first (what a problem often turns on), then the log: each through the same redaction,
    /// and the log's oldest lines go first when it's long, never the details (Redact keeps a log's end).
    /// </summary>
    public static string WithDetails(string details, string log, string userName, string machineName, string profile, IEnumerable<string> secrets = null)
    {
        var keep = secrets?.ToList();
        string head = Redact(details, userName, machineName, profile, keep);
        if (head.Length > 0) head = head.TrimEnd() + "\n\n";
        string body = Redact(log, userName, machineName, profile, keep);
        int room = Math.Max(0, LogMaxChars - head.Length);
        if (body.Length > room) body = body[^room..];
        return head + body;
    }

    /// <summary>
    /// The end of the log, with the account name, the computer's name, profile paths,
    /// addresses, emails and tokens taken out. The log already leaves out who a
    /// notification is from and what it says.
    /// </summary>
    public static string Redact(string log, string userName, string machineName, string profile, IEnumerable<string> secrets = null)
    {
        if (string.IsNullOrEmpty(log)) return "";
        if (log.Length > LogMaxChars) log = log[^LogMaxChars..];
        string s = log;
        foreach (var x in (secrets ?? []).Where(x => !string.IsNullOrWhiteSpace(x) && x.Length >= 4).OrderByDescending(x => x.Length))
            s = s.Replace(x, "<removed>", StringComparison.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(profile)) s = s.Replace(profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        s = UrlRx().Replace(s, "<address>");
        s = EmailRx().Replace(s, "<email>");
        s = IpRx().Replace(s, "<ip>");
        s = LongTokenRx().Replace(s, "<token>");
        foreach (var name in new[] { userName, machineName }.Where(n => !string.IsNullOrWhiteSpace(n) && n.Length >= 3))
            s = Regex.Replace(s, @"(?<![\p{L}\p{N}])" + Regex.Escape(name) + @"(?![\p{L}\p{N}])", "<name>", RegexOptions.IgnoreCase);
        return s;
    }
    [GeneratedRegex(@"\b(?:https?|wss?)://[^\s'""<>)]+", RegexOptions.IgnoreCase)] private static partial Regex UrlRx();
    [GeneratedRegex(@"[\w.+-]+@[\w-]+(?:\.[\w-]+)+")] private static partial Regex EmailRx();
    [GeneratedRegex(@"\b(?:\d{1,3}\.){3}\d{1,3}\b")] private static partial Regex IpRx();
    [GeneratedRegex(@"\b[A-Za-z0-9_\-]{40,}\b")] private static partial Regex LongTokenRx();

    // ---- sending ---------------------------------------------------------------

    public static string Payload(string user, string verifier, FeedbackKind kind, string subject, string text, string version, string windows, bool store, string logs, string tz = null) =>
        new JsonObject
        {
            ["app"] = "isola",   // the feedback hub serves several apps
            ["user"] = user,
            ["verifier"] = verifier,
            ["kind"] = kind == FeedbackKind.Bug ? "bug" : "feature",
            ["subject"] = subject.Trim(),
            ["text"] = text.Trim(),
            ["version"] = version,
            ["windows"] = windows,
            ["source"] = store ? "store" : "github",
            ["tz"] = tz,
            ["logs"] = string.IsNullOrEmpty(logs) ? null : logs,
        }.ToJsonString();

    readonly List<long> reports = new();
    /// <summary>The numbers of the reports this computer has sent, newest last.</summary>
    public IReadOnlyList<long> Reports => reports;

    public readonly record struct Result(string Error, long Report)
    {
        public bool Ok => Error == null;
    }

    /// <summary>
    /// Whether the developer has paused feedback for now: true, false, or null
    /// until asked. Asked when the Feedback page opens (and again after a
    /// minute), so the form can say so before anyone writes. Failing open:
    /// if the service can't be reached, the form stays usable.
    /// </summary>
    public bool? Paused { get; private set; }
    public string PausedMessage { get; private set; } = "";
    DateTime pausedAsked;
    /// <summary>A question about it is on its way: until the answer, the last one may be out of date.</summary>
    public bool Checking => asking > 0;
    int asking;

    public async Task CheckPausedAsync(string endpoint, bool force = false)
    {
        if (string.IsNullOrEmpty(endpoint)) return;
        if (!force && (Checking || Paused != null && now() - pausedAsked < TimeSpan.FromMinutes(1))) return;
        pausedAsked = now();
        Interlocked.Increment(ref asking);
        try
        {
            using var resp = await http.GetAsync(endpoint + "/status?app=isola").ConfigureAwait(false);
            var j = JsonNode.Parse(await resp.Content.ReadAsStringAsync().ConfigureAwait(false));
            Paused = resp.IsSuccessStatusCode && (bool?)j?["paused"] == true;
            PausedMessage = Paused == true ? (string)j?["message"] ?? "" : "";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { Paused = false; PausedMessage = ""; }
        finally { Interlocked.Decrement(ref asking); }
    }

    /// <summary>Sends it: the report's number on success, otherwise what to tell the person.</summary>
    public async Task<Result> SendAsync(string endpoint, FeedbackKind kind, string subject, string text, string version, string windows, bool store, string logs)
    {
        if (string.IsNullOrEmpty(endpoint)) return new("Feedback isn't available in this build.", 0);
        subject = (subject ?? "").Trim();
        text = (text ?? "").Trim();
        if (subject.Length > SubjectMax) subject = subject[..SubjectMax];
        if (text.Length > TextMax) text = text[..TextMax];
        if (Problem(subject, text) is { } p) return new(p, 0);
        string fp = Fingerprint(subject, text);
        try
        {
            using var body = new StringContent(Payload(UserIdFrom(Hardware), VerifierFrom(Hardware), kind, subject, text, version, windows, store, logs, Offset(now())), Encoding.UTF8, "application/json");
            using var resp = await http.PostAsync(endpoint, body).ConfigureAwait(false);
            JsonNode answer = null;
            try { answer = JsonNode.Parse(await resp.Content.ReadAsStringAsync().ConfigureAwait(false)); } catch { }
            string said = (string)answer?["message"] ?? "";
            // whatever it answered, the ID it names is this computer's from now on
            if ((string)answer?["user"] is { } u && ValidUserId(u) && u != assignedId) { assignedId = u; Save(); }
            bool pausedNow = answer?["paused"]?.GetValueKind() == System.Text.Json.JsonValueKind.True;
            switch (resp.StatusCode)
            {
                case HttpStatusCode.OK or HttpStatusCode.Created or HttpStatusCode.Accepted:
                    long number = answer?["report"]?.GetValueKind() == System.Text.Json.JsonValueKind.Number ? (long)answer["report"] : 0;
                    Record(fp, number);
                    return new(null, number);
                case HttpStatusCode.TooManyRequests:
                    // the service counts a day from its own clock: take its word and wait it out here too
                    lastSent ??= now(); if (now() - lastSent > Cooldown) lastSent = now(); Save();
                    return new(said.Length > 0 ? said : "You've sent feedback recently. Try again tomorrow.", 0);
                case HttpStatusCode.Conflict:
                    sent.Add(fp); Save();
                    return new("You've already sent this.", 0);
                case HttpStatusCode.ServiceUnavailable when pausedNow:
                    // paused since the page opened: the page shows it now
                    Paused = true; PausedMessage = said;
                    return new(said.Length > 0 ? said : "Feedback is paused for now. Please try again later.", 0);
                default:
                    App.Log.W("feedback", $"the feedback service answered {(int)resp.StatusCode}");
                    return new(said.Length > 0 ? said : $"Couldn't send it ({(int)resp.StatusCode}). Try again later.", 0);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            App.Log.W("feedback", "couldn't reach the feedback service: " + ex.Message);
            return new("Couldn't reach the feedback service. Check your connection and try again.", 0);
        }
    }

    // ---- the thank-you --------------------------------------------------------------

    /// <summary>
    /// The first name on this Windows account ("Alex" from "Alex Morgan"), for the thank-you after sending. It's said
    /// on this computer only and never sent anywhere. Null when the account has no name that reads as one.
    /// </summary>
    public static string FirstName() => FirstNameOf(DisplayName());

    /// <summary>The account's display name as Windows has it; null if it has none.</summary>
    internal static string DisplayName()
    {
        try
        {
            uint n = 256;
            var buf = new char[n];
            if (!GetUserNameEx(3 /* NameDisplay */, ref buf[0], ref n)) return null;
            return new string(buf, 0, (int)Math.Min(n, (uint)buf.Length));
        }
        catch { return null; }
    }

    // no unsafe code: every app built from the template gets this file, and not every one allows it
    [System.Runtime.InteropServices.LibraryImport("secur32.dll", EntryPoint = "GetUserNameExW", StringMarshalling = System.Runtime.InteropServices.StringMarshalling.Utf16)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static partial bool GetUserNameEx(int format, ref char name, ref uint size);

    /// <summary>A display name's first name; null for an address, a handle with digits, or anything else that isn't one.</summary>
    internal static string FirstNameOf(string display)
    {
        string s = (display ?? "").Trim();
        // "Morgan, Alex": some work accounts put the family name first
        if (s.IndexOf(',') is int comma and > 0) s = s[(comma + 1)..].Trim();
        string first = s.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (first == null || first.Length is < 2 or > 20 || !char.IsLetter(first[0]) || !first.All(c => char.IsLetter(c) || c is '-' or '\'' or '\u2019')) return null;
        return first;
    }

    // ---- what became of them: the list in Settings, and telling the person when it changes ----

    /// <summary>One of this computer's reports as the hub has it now.</summary>
    public sealed record Mine(long Number, string Kind, string Subject, string Status, string Reason, string Reply, bool Planned, DateTime Sent, DateTime Changed)
    {
        public bool Closed => Status == "closed";
        /// <summary>What the person would be told, to compare with what they were: open, planned, or why it was closed (and the reply, if any).</summary>
        public string State => (Closed ? "closed:" + (Reason ?? "done") : Planned ? "planned" : "open")
            + (Closed && Reply is { Length: > 0 } r ? "|" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(r)))[..12] : "");
        /// <summary>"Fixed", "Planned", "Open"...</summary>
        public string Label => Closed ? ReasonLabel(Reason) : Planned ? "Planned" : "Open";
    }

    public static string ReasonLabel(string reason) => reason switch
    {
        "fixed" => "Fixed", "not-planned" => "Not planned", "duplicate" => "Duplicate", "cant-reproduce" => "Can't reproduce", _ => "Done",
    };

    /// <summary>
    /// How long a change has to stand before the person hears of it: a report closed and reopened by mistake (one key
    /// on the hub) is put right well within it, and then nothing is said.
    /// </summary>
    public static readonly TimeSpan Settle = TimeSpan.FromMinutes(10);
    /// <summary>A change older than this, found the first time the list is read, happened before Isola told anyone: not news.</summary>
    public static readonly TimeSpan OldNews = TimeSpan.FromDays(7);

    /// <summary>This computer's reports as the hub last listed them, newest first; null until it has answered.</summary>
    public IReadOnlyList<Mine> History { get; private set; }
    /// <summary>A question about the list is on its way.</summary>
    public bool Fetching => fetching > 0;
    int fetching;
    readonly Dictionary<long, string> told = new();
    /// <summary>The list has been read once: from then on, every change is news (before, only recent ones are).</summary>
    bool looked;

    /// <summary>Whether this computer has ever sent anything (only then is there a list to ask for).</summary>
    public bool HasSent => reports.Count > 0 || assignedId != null || lastSent != null;

    /// <summary>Asks the hub for this computer's reports; false if it couldn't be reached (the last list stays).</summary>
    public async Task<bool> RefreshHistoryAsync(string endpoint, string app = "isola")
    {
        if (string.IsNullOrEmpty(endpoint)) return false;
        Interlocked.Increment(ref fetching);
        try
        {
            var payload = new JsonObject { ["app"] = app, ["verifier"] = VerifierFrom(Hardware) }.ToJsonString();
            using var body = new StringContent(payload, Encoding.UTF8, "application/json");
            using var resp = await http.PostAsync(endpoint + "/mine", body).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) { App.Log.W("feedback", $"the report list answered {(int)resp.StatusCode}"); return false; }
            History = ParseMine(JsonNode.Parse(await resp.Content.ReadAsStringAsync().ConfigureAwait(false)));
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
        {
            App.Log.D("feedback", "couldn't read the report list: " + ex.Message);
            return false;
        }
        finally { Interlocked.Decrement(ref fetching); }
    }

    internal static List<Mine> ParseMine(JsonNode j)
    {
        var list = new List<Mine>();
        if (j?["reports"] is not JsonArray a) return list;
        static DateTime At(JsonNode n) => n?.GetValueKind() == System.Text.Json.JsonValueKind.Number ? DateTimeOffset.FromUnixTimeMilliseconds((long)n).UtcDateTime : DateTime.MinValue;
        foreach (var r in a)
        {
            if (r?["number"]?.GetValueKind() != System.Text.Json.JsonValueKind.Number) continue;
            var sent = At(r["created_at"]);
            var changed = At(r["changed_at"]);
            list.Add(new Mine((long)r["number"], (string)r["kind"] ?? "bug", (string)r["subject"] ?? "", (string)r["status"] ?? "open",
                (string)r["reason"], (string)r["reply"], r["planned"]?.GetValueKind() == System.Text.Json.JsonValueKind.True, sent, changed == DateTime.MinValue ? sent : changed));
        }
        return list;
    }

    /// <summary>
    /// The reports with news for the person: their status differs from what they were last told, and has stood for
    /// <see cref="Settle"/>. Each is then marked told, so it's said once. Closed and reopened again before it settled
    /// is no news at all. The first time ever, changes older than <see cref="OldNews"/> are taken as known.
    /// </summary>
    public List<Mine> TakeNews()
    {
        var news = new List<Mine>();
        if (History == null) return news;
        bool first = !looked;
        foreach (var r in History)
        {
            if (!told.TryGetValue(r.Number, out var was))
                told[r.Number] = was = first && now() - r.Changed > OldNews ? r.State : "open";
            if (r.State == was || now() - r.Changed < Settle) continue;
            told[r.Number] = r.State;
            news.Add(r);
        }
        looked = true;
        Save();
        return news;
    }

    /// <summary>When the next change still settling will have stood long enough (to look again then); null if none is.</summary>
    public DateTime? NextSettled()
    {
        if (History == null) return null;
        DateTime? next = null;
        foreach (var r in History)
            if ((!told.TryGetValue(r.Number, out var was) || was != r.State) && now() - r.Changed < Settle && (next == null || r.Changed + Settle < next)) next = r.Changed + Settle;
        return next;
    }

    void Record(string fp, long number)
    {
        lastSent = now();
        sent.Add(fp);
        if (number > 0) { reports.Add(number); told[number] = "open"; }
        Save();
        App.Log.I("feedback", number > 0 ? $"feedback sent as report {number}" : "feedback sent");
    }
}
