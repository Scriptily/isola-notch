using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Isola.App;

namespace Isola.Services;

public sealed class HaEntity
{
    public string Id = "";
    public string Name = "";
    public string State = "";
    public JsonObject Attr = new();
    public double FetchedAt;
    public string Domain => Id.Split('.')[0];
    public bool On => State is "on" or "open" or "playing" or "home" or "heat" or "cool" or "heat_cool" or "auto" or "dry" or "fan_only" or "unlocked";
    public bool Unavailable => State is "unavailable" or "unknown" && Domain is not ("scene" or "script" or "button" or "input_button");
    /// <summary>Only reports something (a sensor): nothing on it to switch or press.</summary>
    public bool ReadOnly => Domain is "sensor" or "binary_sensor";
    /// <summary>A tap runs it: it has no on and off to show (an automation's on is whether it's enabled, which its tile
    /// showed as a switch, and a tap turned it off instead of running it).</summary>
    public bool Runs => Domain is "scene" or "script" or "button" or "input_button" or "automation";
    public string DeviceClass => Str("device_class");
    // a number set here (a brightness while it's dragged) is held as an int, which TryGetValue<double> refuses: the
    // tile read the light as full while it was dimmed
    public double? Num(string k) => Attr.TryGetPropertyValue(k, out var n) && n is JsonValue v
        ? v.TryGetValue(out double d) ? d : v.TryGetValue(out int i) ? i : v.TryGetValue(out long l) ? l : null
        : null;
    public string Str(string k) => Attr.TryGetPropertyValue(k, out var n) && n is JsonValue v && v.TryGetValue(out string s) ? s : null;
    public List<string> List(string k) => Attr.TryGetPropertyValue(k, out var n) && n is JsonArray a ? a.Select(x => x?.ToString() ?? "").ToList() : new();
    /// <summary>Light brightness 0..1 (HA reports 0..255).</summary>
    public double Brightness => (Num("brightness") ?? (On ? 255 : 0)) / 255.0;
    public bool Dimmable => List("supported_color_modes").Any(m => m is not "onoff") || Attr.ContainsKey("brightness");
    public (byte r, byte g, byte b)? Rgb
    {
        get
        {
            if (Attr.TryGetPropertyValue("rgb_color", out var n) && n is JsonArray a && a.Count == 3)
                return ((byte)a[0].GetValue<double>(), (byte)a[1].GetValue<double>(), (byte)a[2].GetValue<double>());
            return null;
        }
    }
}

public enum HaStatus { NotConfigured, Connecting, Online, Unreachable, Unauthorized, Error }

/// <summary>
/// Home Assistant over its REST API. Treats "not reachable" as an ordinary
/// state - off the home network, HA restarting, a DNS name that only resolves
/// at home - rather than an error: a quick TCP probe decides, requests have
/// short timeouts, and the panel says why it is offline. Polls only while the
/// Home tab is on screen.
/// </summary>
public sealed class HomeAssistant
{
    readonly IClock clock;
    readonly HttpClient http;
    public Func<string> BaseUrl = () => "", Token = () => "";
    public Func<IReadOnlyList<string>> Wanted = () => Array.Empty<string>();
    public HaStatus Status { get; private set; } = HaStatus.NotConfigured;

    /// <summary>
    /// An http:// address that isn't on the local network: the token would cross
    /// the internet unencrypted. Local names and private addresses are fine
    /// (that's how most people reach Home Assistant at home).
    /// </summary>
    public static bool InsecureRemote(string url)
    {
        if (!Uri.TryCreate((url ?? "").Trim(), UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttp) return false;
        string h = u.Host.ToLowerInvariant();
        if (h is "localhost" || h.EndsWith(".local") || h.EndsWith(".lan") || h.EndsWith(".home") || h.EndsWith(".internal") || !h.Contains('.')) return false;
        if (System.Net.IPAddress.TryParse(h, out var ip))
        {
            if (System.Net.IPAddress.IsLoopback(ip)) return false;
            var b = ip.GetAddressBytes();
            if (b.Length == 4 && (b[0] == 10 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] >= 16 && b[1] <= 31 || b[0] == 169 && b[1] == 254 || b[0] == 100 && b[1] >= 64 && b[1] <= 127)) return false;
            if (b.Length == 16 && (ip.IsIPv6LinkLocal || ip.IsIPv6UniqueLocal)) return false;
        }
        return true;
    }
    /// <summary>
    /// The address as it's used: typed without http:// it gets one (https:// when it isn't at home), and a page copied
    /// from the browser (".../lovelace/0") is cut to Home Assistant's own address, which is all it answers on.
    /// </summary>
    public static string CleanUrl(string url)
    {
        url = (url ?? "").Trim();
        if (url.Length == 0) return "";
        if (!url.Contains("://")) url = (InsecureRemote("http://" + url) ? "https://" : "http://") + url;
        return Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && u.Host.Length > 0 ? u.GetLeftPart(UriPartial.Authority) : url;
    }
    /// <summary>When it was last reachable (never: negative infinity).</summary>
    public double LastOnlineAt { get; private set; } = double.NegativeInfinity;

    /// <summary>
    /// Whether the island should offer its Home tab: set up, and reachable or
    /// recently so (a short network blip mustn't make the tab blink away), or
    /// still on its first connection.
    /// </summary>
    public bool Usable => Configured && (Status is HaStatus.Online or HaStatus.Connecting && double.IsNegativeInfinity(LastOnlineAt) || Status == HaStatus.Online || clock.Now - LastOnlineAt < 120);
    public string StatusText { get; private set; } = "Not set up";
    public readonly Dictionary<string, HaEntity> Entities = new();
    public List<HaEntity> All { get; private set; } = new();     // full list, for the settings picker
    public event Action Changed;                                 // UI thread
    bool busy;
    double lastFetch = -1e9;
    public bool Configured => !string.IsNullOrWhiteSpace(BaseUrl()) && !string.IsNullOrWhiteSpace(Token());

    public HomeAssistant(IClock c, HttpMessageHandler handler = null)
    {
        clock = c;
        http = new HttpClient(handler ?? new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(3), PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
        { Timeout = TimeSpan.FromSeconds(6) };
    }

    void Set(HaStatus s, string text)
    {
        if (s != Status) Log.I("ha", $"{Status} -> {s}: {text}");
        Status = s; StatusText = text;
        if (s == HaStatus.Online) LastOnlineAt = clock.Now;
    }

    /// <summary>TCP connect to the host:port within a short budget.</summary>
    async Task<(bool ok, string why)> Probe(Uri u)
    {
        try
        {
            IPAddress[] addrs;
            try { addrs = await Dns.GetHostAddressesAsync(u.Host).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
            catch { return (false, $"can't resolve {u.Host} (not on your home network?)"); }
            using var sock = new Socket(SocketType.Stream, ProtocolType.Tcp);
            using var cts = new CancellationTokenSource(1800);
            await sock.ConnectAsync(addrs, u.Port, cts.Token).ConfigureAwait(false);
            return (true, "");
        }
        catch (OperationCanceledException) { return (false, $"{u.Host} isn't answering"); }
        catch (Exception ex) { Log.D("ha", "probe: " + ex.Message); return (false, NetError.InWords(ex, u.Host)); }
    }

    HttpRequestMessage Req(HttpMethod m, string path, string body = null)
    {
        var r = new HttpRequestMessage(m, BaseUrl().TrimEnd('/') + path);
        r.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", Token());
        if (body != null) r.Content = new StringContent(body, Encoding.UTF8, "application/json");
        return r;
    }

    /// <summary>Refresh the wanted entities (or everything, for the picker).</summary>
    public async Task RefreshAsync(bool all = false)
    {
        if (!Configured) { Ui.Post(() => { Set(HaStatus.NotConfigured, "Add your Home Assistant URL and token in Settings"); Changed?.Invoke(); }); return; }
        if (busy) return;
        busy = true;
        try
        {
            if (!Uri.TryCreate(BaseUrl(), UriKind.Absolute, out var u)) { Ui.Post(() => Set(HaStatus.Error, "The Home Assistant URL isn't valid")); return; }
            if (Status != HaStatus.Online)
            {
                Ui.Post(() => { if (Status != HaStatus.Online) Set(HaStatus.Connecting, "Connecting…"); Changed?.Invoke(); });
                var (ok, why) = await Probe(u).ConfigureAwait(false);
                if (!ok) { Ui.Post(() => { Set(HaStatus.Unreachable, why); Changed?.Invoke(); }); return; }
            }
            var wanted = Wanted();
            List<HaEntity> got;
            if (all || wanted.Count > 12)
            {
                using var resp = await http.SendAsync(Req(HttpMethod.Get, "/api/states")).ConfigureAwait(false);
                if (!await Check(resp).ConfigureAwait(false)) return;
                var arr = JsonNode.Parse(await resp.Content.ReadAsStringAsync().ConfigureAwait(false)) as JsonArray;
                got = arr?.Select(Parse).Where(e => e != null).ToList() ?? new();
            }
            else
            {
                got = new();
                foreach (var id in wanted)
                {
                    using var resp = await http.SendAsync(Req(HttpMethod.Get, "/api/states/" + id)).ConfigureAwait(false);
                    if (resp.StatusCode == HttpStatusCode.NotFound) { got.Add(new HaEntity { Id = id, Name = id, State = "missing" }); continue; }
                    if (!await Check(resp).ConfigureAwait(false)) return;
                    var e = Parse(JsonNode.Parse(await resp.Content.ReadAsStringAsync().ConfigureAwait(false)));
                    if (e != null) got.Add(e);
                }
            }
            Ui.Post(() =>
            {
                double now = clock.Now;
                foreach (var e in got)
                {
                    e.FetchedAt = now;
                    // a change you asked for keeps showing until Home Assistant reports it (a cloud device, like an
                    // LG air conditioner, takes seconds): the tile went back to off a second after the tap, then on
                    // again, and a mode stepped through went back and forth
                    if (pending.TryGetValue(e.Id, out var p))
                    {
                        // more on its way: 19, then 20 again, was "confirmed" by the 20 from before either got there
                        if (Waiting(e.Id)) continue;
                        if (Confirms(p, e)) pending.Remove(e.Id);
                        else if (now > p.Until) { pending.Remove(e.Id); Log.D("ha", $"{e.Id}: no confirmation in {ConfirmWithin:0} s; showing what Home Assistant reports"); }
                        else continue;
                    }
                    Entities[e.Id] = e;
                    if (e.Domain == "climate") Remember(e);
                }
                if (all || wanted.Count > 12) All = got.OrderBy(e => e.Domain).ThenBy(e => e.Name).ToList();
                lastFetch = now;
                Set(HaStatus.Online, $"Connected · {got.Count} entities");
                Changed?.Invoke();
            });
        }
        catch (TaskCanceledException) { Ui.Post(() => { Set(HaStatus.Unreachable, "Home Assistant timed out"); Changed?.Invoke(); }); }
        catch (HttpRequestException ex) { Log.W("ha", "refresh failed: " + ex.Message); Ui.Post(() => { Set(HaStatus.Unreachable, NetError.InWords(ex, "Home Assistant")); Changed?.Invoke(); }); }
        catch (Exception ex) { Log.E("ha", "refresh failed", ex); Ui.Post(() => { Set(HaStatus.Error, ex.Message); Changed?.Invoke(); }); }
        finally { busy = false; }
    }

    async Task<bool> Check(HttpResponseMessage r)
    {
        if (r.IsSuccessStatusCode) return true;
        string why = r.StatusCode == HttpStatusCode.Unauthorized ? "The access token was rejected" : $"Home Assistant answered {(int)r.StatusCode}";
        var st = r.StatusCode == HttpStatusCode.Unauthorized ? HaStatus.Unauthorized : HaStatus.Error;
        Ui.Post(() => { Set(st, why); Changed?.Invoke(); });
        await Task.CompletedTask;
        return false;
    }

    static HaEntity Parse(JsonNode n)
    {
        if (n is not JsonObject o) return null;
        var e = new HaEntity { Id = o["entity_id"]?.ToString() ?? "", State = o["state"]?.ToString() ?? "" };
        if (o["attributes"] is JsonObject a) { e.Attr = (JsonObject)a.DeepClone(); e.Name = a["friendly_name"]?.ToString(); }
        if (string.IsNullOrWhiteSpace(e.Name)) e.Name = e.Id;
        return e;
    }

    /// <summary>A change asked for and shown at once, until Home Assistant reports it (or <see cref="ConfirmWithin"/> passes).</summary>
    internal sealed class Pending
    {
        public double Until;
        public string State;                                   // the state asked for, if it changed
        public readonly Dictionary<string, JsonNode> Attrs = new();   // the attributes asked for
        public Func<HaEntity, bool> Confirm;                   // or what counts as done ("on" in whatever mode)
        public string BeforeState; public JsonObject BeforeAttr; // put back if the call fails
    }
    readonly Dictionary<string, Pending> pending = new();
    internal const double ConfirmWithin = 15;

    internal static bool Confirms(Pending p, HaEntity got)
    {
        if (p.Confirm != null) return p.Confirm(got);
        if (p.State != null && got.State != p.State) return false;
        foreach (var (k, v) in p.Attrs) { got.Attr.TryGetPropertyValue(k, out var g); if (!Same(k, v, g)) return false; }
        return true;
    }

    /// <summary>
    /// Equal, numbers within a hair (a brightness of 127 asked for comes back as 128; 21 as 21.0). A temperature has no
    /// such slack: half a degree is a step of its own, and so is one in 72 °F, and the one from before passed for it.
    /// </summary>
    static bool Same(string name, JsonNode a, JsonNode b)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        if (a is JsonValue && b is JsonValue && double.TryParse(a.ToJsonString(), System.Globalization.NumberStyles.Float, inv, out double da)
            && double.TryParse(b.ToJsonString(), System.Globalization.NumberStyles.Float, inv, out double db))
            return Math.Abs(da - db) <= (name == "temperature" ? 0.05 : Math.Max(0.6, Math.Abs(db) * 0.02));
        return JsonNode.DeepEquals(a, b);
    }

    /// <summary>A change on its way to Home Assistant, not yet reported back (tests).</summary>
    internal bool IsPending(string entityId) => pending.ContainsKey(entityId);
    readonly Dictionary<string, double> calling = new();   // entity -> when its service call went out

    /// <summary>A refresh is in flight.</summary>
    public bool Busy => busy;
    /// <summary>When the service call for this entity went out, or NaN if none is in flight.</summary>
    public double CallingSince(string entityId) => calling.TryGetValue(entityId, out var t) ? t : double.NaN;

    /// <summary>
    /// Call a service. The local state flips immediately (optimistic) so the tile
    /// answers on the same frame; the next refresh, a moment later, confirms it.
    /// </summary>
    public async Task Call(string domain, string service, string entityId, Action<JsonObject> extra = null, Action<HaEntity> optimistic = null,
        Func<HaEntity, bool> confirmed = null)
    {
        if (!Configured) return;
        if (optimistic != null && Entities.TryGetValue(entityId, out var ent))
        {
            // what this call changes, to recognize when Home Assistant reports it; a second change before then builds
            // on the first (its "before" is still the real state, to put back if the call fails)
            pending.TryGetValue(entityId, out var prev);
            string beforeState = ent.State; var beforeAttr = (JsonObject)ent.Attr.DeepClone();
            optimistic(ent);
            var p = new Pending { Until = clock.Now + ConfirmWithin, Confirm = confirmed, BeforeState = prev?.BeforeState ?? beforeState, BeforeAttr = prev?.BeforeAttr ?? beforeAttr };
            if (ent.State != beforeState) p.State = ent.State; else if (prev?.State != null) p.State = prev.State;
            if (prev != null && confirmed == null) foreach (var (k, v) in prev.Attrs) p.Attrs[k] = v?.DeepClone();
            foreach (var (k, v) in ent.Attr) if (!JsonNode.DeepEquals(v, beforeAttr[k])) p.Attrs[k] = v?.DeepClone();
            pending[entityId] = p;
            Changed?.Invoke();
        }
        calling[entityId] = clock.Now;
        var body = new JsonObject { ["entity_id"] = entityId };
        extra?.Invoke(body);
        var ask = new Asked(domain, service, body);
        List<Asked> next = null;
        if (OneByOne(domain) && !Take(entityId, ask, out next)) return;   // the one on its way sends it, and looks for the answer
        bool done;
        try
        {
            while (true)
            {
                done = await Send(ask, () => { lock (turns) return next == null || !next.Any(n => n.Service == ask.Service || n.Service == "turn_off"); }).ConfigureAwait(false);
                if (next == null) break;
                lock (turns)
                {
                    if (next.Count == 0) { turns.Remove(entityId); break; }
                    ask = next[0]; next.RemoveAt(0);
                }
                // it has as long as any to show, counted from when it goes
                Ui.Post(() => { if (pending.TryGetValue(entityId, out var p)) p.Until = clock.Now + ConfirmWithin; });
            }
        }
        catch (Exception ex)
        {
            lock (turns) turns.Remove(entityId);
            Log.W("ha", $"{ask.Domain}.{ask.Service} failed: {ex.Message}");
            Ui.Post(() =>
            {
                // it never got there: the tile goes back to how it really is
                if (pending.Remove(entityId, out var p) && Entities.TryGetValue(entityId, out var back)) { back.State = p.BeforeState; back.Attr = p.BeforeAttr; }
                Set(HaStatus.Unreachable, "Couldn't reach Home Assistant"); Changed?.Invoke();
            });
            return;
        }
        finally { Ui.Post(() => { calling.Remove(entityId); Changed?.Invoke(); }); }
        if (!done)
        {
            // refused: it won't happen, so the tile shows what is, now and not when the wait for it runs out
            Ui.Post(() => { if (!Waiting(entityId)) pending.Remove(entityId); });
            await RefreshAsync().ConfigureAwait(false);
            return;
        }
        // looked at again a few times, sooner than the regular refresh, so the change is confirmed (or not) promptly
        foreach (int ms in new[] { 700, 1500, 3000, 5000, 6000 })
        {
            await Task.Delay(ms).ConfigureAwait(false);
            bool waiting = false;
            var told = new TaskCompletionSource();
            Ui.Post(() => { waiting = pending.ContainsKey(entityId); told.TrySetResult(); });
            await Task.WhenAny(told.Task, Task.Delay(1000)).ConfigureAwait(false);
            if (!waiting) break;
            await RefreshAsync().ConfigureAwait(false);
        }
    }

    // ---- one change at a time ----
    // Two quick presses on an air conditioner's minus went out 0.3 s apart. The second got there while the device was
    // still busy with the first, Home Assistant answered 500, and the card said 18 with the room set to 19. So a device
    // gets its next change once the one before is done, and what's changed again meanwhile goes as one: the last of it.

    sealed record Asked(string Domain, string Service, JsonObject Body);
    readonly Dictionary<string, List<Asked>> turns = new();   // entity -> what waits for the call on its way; any thread

    /// <summary>
    /// What a second press adds to. The others go out as they're pressed: a script runs for as long as it likes, and a
    /// tap on a moving cover is for now.
    /// </summary>
    static bool OneByOne(string domain) => domain is "climate" or "light" or "fan" or "humidifier" or "switch" or "input_boolean" or "number" or "input_number" or "select" or "input_select";
    /// <summary>It asks for how things should be, so the last one counts, and asked twice does no harm (a toggle does neither).</summary>
    static bool Settles(string service) => service.StartsWith("set_") || service is "turn_on" or "turn_off" or "select_option";

    /// <summary>True if it's to go now, with the list of what comes after it; false if it waits there, or joined one that does.</summary>
    bool Take(string id, Asked ask, out List<Asked> next)
    {
        lock (turns)
        {
            if (!turns.TryGetValue(id, out next)) { turns[id] = next = new(); return true; }
            if (next.LastOrDefault() is { } last && last.Service == ask.Service && last.Domain == ask.Domain && Settles(ask.Service))
                foreach (var (k, v) in ask.Body) last.Body[k] = v?.DeepClone();
            else next.Add(ask);
            return false;
        }
    }
    bool Waiting(string id) { lock (turns) return turns.TryGetValue(id, out var next) && next.Count > 0; }

    internal static double[] TryAgainIn = { 1, 2.5 };
    /// <summary>
    /// Whether Home Assistant did it. A device that's still busy (with a press on its own remote, say) makes it answer
    /// 5xx: asked again twice, unless something newer waits that says otherwise.
    /// </summary>
    async Task<bool> Send(Asked a, Func<bool> worthIt)
    {
        string json = a.Body.ToJsonString();
        for (int i = 0; ; i++)
        {
            Log.I("ha", $"call {a.Domain}.{a.Service} {json}");
            using (var resp = await http.SendAsync(Req(HttpMethod.Post, $"/api/services/{a.Domain}/{a.Service}", json)).ConfigureAwait(false))
            {
                if (resp.IsSuccessStatusCode) return true;
                Log.W("ha", $"{a.Domain}.{a.Service} -> {(int)resp.StatusCode}");
                if ((int)resp.StatusCode < 500 || i == TryAgainIn.Length || !OneByOne(a.Domain) || !Settles(a.Service) || !worthIt()) return false;
            }
            await Task.Delay(TimeSpan.FromSeconds(TryAgainIn[i])).ConfigureAwait(false);
            if (!worthIt()) return false;
        }
    }

    // ---- the mode an air conditioner comes back on in ----
    // Turned on, a climate device runs in the mode it last ran in, and Home Assistant says which only once the device
    // has reported (seconds, for a cloud one). The tile showed the first mode in its list meanwhile: "dry" for a
    // second, on an air conditioner that only ever runs "cool". It now shows the mode it was last seen in here, or
    // that Home Assistant's history has for it, and plain "On" if neither knows.
    readonly Dictionary<string, string> lastMode = new();
    readonly HashSet<string> historyAsked = new();

    void Remember(HaEntity e)
    {
        if (e.State is not ("off" or "unavailable" or "unknown" or "")) { lastMode[e.Id] = e.State; return; }
        if (e.State == "off" && !lastMode.ContainsKey(e.Id) && historyAsked.Add(e.Id)) _ = LastModeFromHistory(e.Id);
    }

    /// <summary>The mode it was last on in, from the last ten days of Home Assistant's history.</summary>
    async Task LastModeFromHistory(string id)
    {
        try
        {
            string from = DateTime.UtcNow.AddDays(-10).ToString("yyyy-MM-ddTHH:mm:ss\\Z", System.Globalization.CultureInfo.InvariantCulture);
            using var resp = await http.SendAsync(Req(HttpMethod.Get, $"/api/history/period/{from}?filter_entity_id={id}&minimal_response&no_attributes")).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return;
            var rows = (JsonNode.Parse(await resp.Content.ReadAsStringAsync().ConfigureAwait(false)) as JsonArray)?.FirstOrDefault() as JsonArray;
            string mode = rows?.Select(r => r?["state"]?.ToString()).LastOrDefault(s => s is not (null or "off" or "unavailable" or "unknown" or ""));
            if (mode != null) Ui.Post(() => lastMode.TryAdd(id, mode));
        }
        catch (Exception ex) { Log.D("ha", "no history for the last mode: " + ex.Message); }
    }

    /// <summary>The mode a climate device will come on in, as far as anyone here knows; null when nobody does.</summary>
    internal string ComesOnIn(HaEntity e) => lastMode.GetValueOrDefault(e.Id);

    /// <summary>The obvious "tap" action for an entity.</summary>
    public void Tap(HaEntity e)
    {
        switch (e.Domain)
        {
            case "light": case "switch": case "fan": case "input_boolean": case "humidifier": case "siren":
                _ = Call(e.Domain, "toggle", e.Id, null, x => x.State = x.On ? "off" : "on"); break;
            case "scene": _ = Call("scene", "turn_on", e.Id); break;
            // runs its actions now, whatever its triggers and conditions (enabled or not: enabling is Home Assistant's)
            case "automation": _ = Call("automation", "trigger", e.Id); break;
            // running until Home Assistant says it ran: on (still running) or a new last_triggered (a short script
            // was done before anyone looked). Waiting for "on" alone kept a quick script "Running…" for the full 15 s
            case "script": { string ran = e.Str("last_triggered"); _ = Call("script", "turn_on", e.Id, null, x => x.State = "on", s => s.On || s.Str("last_triggered") != ran); break; }
            case "button": _ = Call("button", "press", e.Id); break;
            case "input_button": _ = Call("input_button", "press", e.Id); break;
            // these report a step on the way (opening, locking, returning): any change from before counts as done
            case "cover": { string was = e.State; _ = Call("cover", "toggle", e.Id, null, x => x.State = x.State is "open" or "opening" ? "closing" : "opening", s => s.State != was); break; }
            case "lock": { string was = e.State; _ = Call("lock", e.State == "locked" ? "unlock" : "lock", e.Id, null, x => x.State = x.State == "locked" ? "unlocked" : "locked", s => s.State != was); break; }
            // a player that's off turns on, one playing pauses, a paused or idle one plays; one that's on with nothing
            // to play (a TV on its home screen) turns off, as a light's tile would
            case "media_player":
            {
                string was = e.State;
                var (service, next) = e.State switch
                {
                    "off" or "standby" => ("turn_on", "on"),
                    "playing" => ("media_pause", "paused"),
                    "paused" or "idle" => ("media_play", "playing"),
                    _ => ("turn_off", "off"),
                };
                _ = Call("media_player", service, e.Id, null, x => x.State = next, s => s.State != was);
                break;
            }
            // only reports: nothing to do (their tiles take no taps; a search result can still name one)
            case "sensor": case "binary_sensor": break;
            // on: the mode it comes back in is the device's to say (the last one it ran), so any mode but off counts
            case "climate":
                if (e.State == "off") _ = Call("climate", "turn_on", e.Id, null, x => x.State = ComesOnIn(x) ?? "on", s => s.State is not ("off" or "unavailable"));
                else _ = Call("climate", "turn_off", e.Id, null, x => x.State = "off");
                break;
            case "vacuum": { string was = e.State; _ = Call("vacuum", e.State == "cleaning" ? "return_to_base" : "start", e.Id, null, x => x.State = x.State == "cleaning" ? "returning" : "cleaning", s => s.State != was); break; }
            default: _ = Call("homeassistant", "toggle", e.Id, null, x => x.State = x.On ? "off" : "on"); break;
        }
    }

    public void SetBrightness(HaEntity e, double v) =>
        _ = Call("light", "turn_on", e.Id, b => b["brightness_pct"] = (int)Math.Round(Math.Clamp(v, 0.01, 1) * 100), x => { x.State = "on"; x.Attr["brightness"] = (int)(v * 255); });

    /// <summary>The target a step up or down from what's asked for so far, within what the device takes.</summary>
    public void StepTemperature(HaEntity e, int by)
    {
        if (e.Num("temperature") is not { } now) return;
        double to = Math.Clamp(now + by * (e.Num("target_temp_step") ?? 1), Math.Min(now, e.Num("min_temp") ?? double.MinValue), Math.Max(now, e.Num("max_temp") ?? double.MaxValue));
        if (to != now) SetTemperature(e, to);
    }

    public void SetTemperature(HaEntity e, double t) =>
        _ = Call("climate", "set_temperature", e.Id, b => b["temperature"] = t, x => x.Attr["temperature"] = t);

    public void SetHvacMode(HaEntity e, string mode) =>
        _ = Call("climate", "set_hvac_mode", e.Id, b => b["hvac_mode"] = mode, x => x.State = mode);

    public void SetFanPercent(HaEntity e, double p) =>
        _ = Call("fan", "set_percentage", e.Id, b => b["percentage"] = (int)Math.Round(p * 100), x => { x.State = p > 0 ? "on" : "off"; x.Attr["percentage"] = (int)(p * 100); });

    public void SetNumber(HaEntity e, double v) =>
        _ = Call(e.Domain, "set_value", e.Id, b => b["value"] = v, x => x.State = v.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public void SelectOption(HaEntity e, string opt) =>
        _ = Call(e.Domain, "select_option", e.Id, b => b["option"] = opt, x => x.State = opt);

    public bool Stale(double seconds) => clock.Now - lastFetch > seconds;

    /// <summary>A weather entity's state, for the weather service.</summary>
    public async Task<HaEntity> GetAsync(string id)
    {
        if (!Configured) return null;
        try
        {
            if (!Uri.TryCreate(BaseUrl(), UriKind.Absolute, out var u)) return null;
            var (ok, _) = await Probe(u).ConfigureAwait(false);
            if (!ok) return null;
            using var resp = await http.SendAsync(Req(HttpMethod.Get, "/api/states" + (string.IsNullOrEmpty(id) ? "" : "/" + id))).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            var node = JsonNode.Parse(await resp.Content.ReadAsStringAsync().ConfigureAwait(false));
            if (node is JsonArray arr) return arr.Select(Parse).FirstOrDefault(e => e != null && e.Domain == "weather");
            return Parse(node);
        }
        catch (Exception ex) { Log.D("ha", "get failed: " + ex.Message); return null; }
    }

    /// <summary>weather.get_forecasts (HA 2023.9+), returns the forecast list or null.</summary>
    public async Task<JsonArray> ForecastAsync(string id, string type)
    {
        try
        {
            using var resp = await http.SendAsync(Req(HttpMethod.Post, "/api/services/weather/get_forecasts?return_response",
                new JsonObject { ["entity_id"] = id, ["type"] = type }.ToJsonString())).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            var n = JsonNode.Parse(await resp.Content.ReadAsStringAsync().ConfigureAwait(false));
            return n?["service_response"]?[id]?["forecast"] as JsonArray;
        }
        catch { return null; }
    }
}
