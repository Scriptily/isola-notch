using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Isola.App;

namespace Isola.Services;

/// <summary>
/// The programs behind downloading and converting, kept beside Isola and up to
/// date by it: yt-dlp (downloads from YouTube and most other sites), FFmpeg
/// (merges, converts and extracts audio; the "essentials" build, and only its
/// ffmpeg.exe, since yt-dlp no longer needs ffprobe) and QuickJS (a 2 MB
/// JavaScript engine yt-dlp uses to read YouTube's player, instead of the
/// 100 MB one it asks for by default). About 130 MB in all.
///
/// They aren't in the installer's file, which stays small: the setup wizard
/// fetches them as its last step, and Isola itself as it starts when they're
/// missing (the Store version's first start, or an update from a version that
/// waited until they were needed). It checks for new versions once a day
/// (yt-dlp changes often, as sites do). Removed in Settings, they stay gone
/// until something needs them (<see cref="Declined"/>).
/// Every file comes from that project's own GitHub releases and must match the
/// SHA-256 GitHub publishes for it, or it's thrown away. A new version is put
/// in place only once it's whole and verified, and never while a download is
/// using the old one. They live in Isola's program folder (download-tools),
/// so uninstalling Isola removes them; the Store version keeps them in its own
/// data folder, which Windows removes with it.
/// </summary>
public sealed class DownloadTools
{
    public sealed record Tool(string Id, string Name, string Repo, string Exe, Func<string, bool> IsAsset, string ZipEntry);

    public static readonly Tool[] All =
    {
        new("yt-dlp", "yt-dlp", "yt-dlp/yt-dlp", "yt-dlp.exe", n => n == "yt-dlp.exe", null),
        new("ffmpeg", "FFmpeg", "GyanD/codexffmpeg", "ffmpeg.exe", n => n.EndsWith("-essentials_build.zip", StringComparison.OrdinalIgnoreCase), "bin/ffmpeg.exe"),
        new("quickjs", "QuickJS", "quickjs-ng/quickjs", "qjs.exe", n => n == "qjs-windows-x86_64.exe", null),
    };

    public sealed class Installed
    {
        public string Version { get; set; } = "";
        public string Sha256 { get; set; } = "";
        public DateTime At { get; set; }
    }

    readonly HttpClient http;
    readonly IClock clock;
    public string Dir { get; }
    string StateFile => Path.Combine(Dir, "versions.json");
    Dictionary<string, Installed> installed = new();
    public Func<bool> Enabled = () => true;
    /// <summary>Settings -> About -> Update automatically: the daily look for new versions follows it, as Isola's own does.</summary>
    public Func<bool> AutoUpdate = () => true;
    /// <summary>
    /// The file that says the tools were removed on purpose: Isola doesn't bring them back by itself while it's there.
    /// Beside the data, not the tools, whose folder goes with them. Null keeps no note (tests).
    /// </summary>
    public string RemovedNote;
    /// <summary>Removed in Settings, and nothing has needed them since.</summary>
    public bool Declined { get { try { return RemovedNote != null && File.Exists(RemovedNote); } catch { return false; } } }
    /// <summary>The connection is one that's paid for by the amount used: the first download waits for another.</summary>
    public Func<bool> Metered = () => false;
    /// <summary>Windows calls the connection metered (a phone's hotspot, a plan with a limit), or it's roaming. Not known: not metered.</summary>
    public static bool OnMetered()
    {
        try
        {
            var cost = Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile()?.GetConnectionCost();
            return cost != null && (cost.Roaming || cost.NetworkCostType is Windows.Networking.Connectivity.NetworkCostType.Fixed or Windows.Networking.Connectivity.NetworkCostType.Variable);
        }
        catch { return false; }
    }
    /// <summary>A download or conversion is running (a tool in use can't be replaced).</summary>
    public Func<bool> InUse = () => false;
    public event Action Changed;

    public string Status { get; private set; } = "";
    /// <summary>0..1 while fetching, else -1.</summary>
    public double Progress { get; private set; } = -1;
    public bool Busy { get => Volatile.Read(ref taken) == 1; private set => Volatile.Write(ref taken, value ? 1 : 0); }
    int taken;
    /// <summary>One check at a time: two downloads started together both asked for the tools, and wrote the same file.</summary>
    bool Take() => Interlocked.CompareExchange(ref taken, 1, 0) == 0;
    /// <summary>The tool downloading right now (the island shows its progress), else null.</summary>
    public string Fetching { get; private set; }
    /// <summary>Whether <see cref="Fetching"/> replaces an older copy (an update) rather than getting it the first time.</summary>
    public bool FetchingUpdate { get; private set; }
    /// <summary>
    /// Tools finished downloading in one check: each one's name, version, and whether it replaced an older
    /// copy. Once per batch: a notice per tool covered the island while the next one downloaded.
    /// </summary>
    public event Action<IReadOnlyList<(string name, string version, bool update)>> Fetched;
    /// <summary>The tools were removed, freeing this many bytes (the island says so).</summary>
    public event Action<long> Removed;
    public DateTime LastCheck { get; private set; }
    long timer;

    public DownloadTools(string dir, IClock c, HttpMessageHandler handler = null)
    {
        Dir = dir; clock = c;
        http = handler == null ? new HttpClient() : new HttpClient(handler);
        http.Timeout = TimeSpan.FromMinutes(15);
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Isola-Tools/1.0");
        http.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        try { if (File.Exists(StateFile)) installed = JsonSerializer.Deserialize(File.ReadAllText(StateFile), ToolsJson.Default.DictionaryStringInstalled) ?? new(); }
        catch (Exception ex) { Log.W("tools", "versions.json unreadable: " + ex.Message); }
        Status = Ready ? Summary() : "Not installed yet";
    }

    public string PathOf(string id) => Path.Combine(Dir, All.First(t => t.Id == id).Exe);
    public bool Has(Tool t) => File.Exists(Path.Combine(Dir, t.Exe));
    public bool Ready => All.All(Has);
    public string VersionOf(string id) => installed.TryGetValue(id, out var i) && Has(All.First(t => t.Id == id)) ? i.Version : null;
    public long Bytes
    {
        get { try { return Directory.Exists(Dir) ? new DirectoryInfo(Dir).EnumerateFiles("*.exe").Sum(f => f.Length) : 0; } catch { return 0; } }
    }
    public string Summary() => string.Join(" · ", All.Where(Has).Select(t => $"{t.Name} {VersionOf(t.Id) ?? "?"}"));

    void Set(string s, double progress = -1) { Status = s; Progress = progress; Ui.Post(() => Changed?.Invoke()); }

    /// <summary>How soon after a start the missing tools are fetched, how long before another try after one that failed, and the usual look for new versions.</summary>
    internal const double FirstSeconds = 8, RetrySeconds = 600, UpdateSeconds = 90;

    /// <summary>Missing: fetched right after start. There: new versions looked for soon after, then once a day.</summary>
    public void Start()
    {
        Ui.Cancel(ref timer);
        timer = Ui.After(Ready || Declined ? UpdateSeconds : FirstSeconds, () => { _ = CheckAsync(false); });
    }

    /// <summary>The next look by itself: a day, or ten minutes while the tools it should have fetched still aren't there (offline, a metered connection).</summary>
    void Next()
    {
        Ui.Post(() => { Ui.Cancel(ref timer); timer = Ui.After(!Ready && Enabled() && !Declined ? RetrySeconds : 24 * 3600, () => { _ = CheckAsync(false); }); });
    }

    /// <summary>Gets any missing tool and updates old ones. Returns whether all are ready.</summary>
    public async Task<bool> CheckAsync(bool userAsked, CancellationToken ct = default)
    {
        // on its own (at startup, then daily): only with downloads on. Missing tools are part of Isola and come whether or
        // not it updates itself; new versions of the ones here follow that setting. Removed on purpose, they stay gone
        bool missing = userAsked || !Declined && !Metered(), updates = userAsked || AutoUpdate();
        if (!userAsked && (!Enabled() || !(missing && !Ready) && !updates)) { Next(); return Ready; }
        if (!Take()) { while (Busy && !ct.IsCancellationRequested) await Task.Delay(250, ct).ConfigureAwait(false); return Ready; }
        try
        {
            Directory.CreateDirectory(Dir);
            bool fresh = !Ready;
            var landed = new List<(string, string, bool)>();
            for (int i = 0; i < All.Length; i++)
            {
                var t = All[i];
                if (Has(t) ? !updates : !missing) continue;
                Set(fresh ? $"Getting {t.Name}…" : $"Checking {t.Name}…", fresh ? (double)i / All.Length : -1);
                var latest = await LatestAsync(t, ct).ConfigureAwait(false);
                if (latest == null) { if (!Has(t)) { Set($"Couldn't reach GitHub for {t.Name}. Try again later."); return false; } continue; }
                var (ver, url, sha, size) = latest.Value;
                if (Has(t) && installed.TryGetValue(t.Id, out var have) && have.Version == ver) continue;
                if (Has(t) && InUse()) { Log.I("tools", $"{t.Name} {ver} waits: a download is using it"); continue; }
                Log.I("tools", $"{t.Name}: {(Has(t) ? "updating to" : "getting")} {ver} ({size / 1_000_000} MB)");
                bool update = Has(t);
                Fetching = t.Name; FetchingUpdate = update;   // stays set between tools, so the island's activity doesn't flicker
                await FetchAsync(t, ver, url, sha, size, (double)i / All.Length, 1.0 / All.Length, true, ct).ConfigureAwait(false);
                landed.Add((t.Name, ver, update));
            }
            LastCheck = DateTime.Now;
            Fetching = null;
            Set(Ready ? Summary() : "Not installed yet");
            if (Ready) Wanted();
            if (landed.Count > 0) Ui.Post(() => Fetched?.Invoke(landed));
            return Ready;
        }
        catch (OperationCanceledException) { Set(Ready ? Summary() : "Stopped"); return Ready; }
        catch (Exception ex)
        {
            Log.W("tools", "check failed: " + ex.Message);
            Set(ex is ToolsException ? ex.Message : "Couldn't get the tools. Check your connection and try again.");
            return Ready;
        }
        finally { Busy = false; Fetching = null; Next(); Ui.Post(() => Changed?.Invoke()); }
    }

    /// <summary>They're here again because something needed them: the removal is over.</summary>
    void Wanted() { try { if (RemovedNote != null) File.Delete(RemovedNote); } catch { } }

    /// <summary>
    /// Gets one tool if it's missing (screen recording needs only FFmpeg, and needs it whether or not downloads are
    /// on): the same verified download from the project's own GitHub releases. Whether it's there now.
    /// </summary>
    public async Task<bool> EnsureAsync(string id, CancellationToken ct = default)
    {
        var t = All.First(x => x.Id == id);
        if (Has(t)) return true;
        while (!Take()) await Task.Delay(250, ct).ConfigureAwait(false);
        if (Has(t)) { Busy = false; return true; }
        try
        {
            Directory.CreateDirectory(Dir);
            Set($"Getting {t.Name}…", 0);
            var latest = await LatestAsync(t, ct).ConfigureAwait(false);
            if (latest == null) { Set($"Couldn't reach GitHub for {t.Name}. Try again later."); return false; }
            var (ver, url, sha, size) = latest.Value;
            Log.I("tools", $"{t.Name}: getting {ver} ({size / 1_000_000} MB) on its own");
            Fetching = t.Name; FetchingUpdate = false;
            await FetchAsync(t, ver, url, sha, size, 0, 1, true, ct).ConfigureAwait(false);
            Set(Ready ? Summary() : "Not installed yet");
            return Has(t);
        }
        catch (OperationCanceledException) { return Has(t); }
        catch (Exception ex) { Log.W("tools", $"getting {t.Name} failed: " + ex.Message); Set(ex is ToolsException ? ex.Message : $"Couldn't get {t.Name}."); return false; }
        finally { Busy = false; Fetching = null; Ui.Post(() => Changed?.Invoke()); }
    }

    sealed class ToolsException(string m) : Exception(m);

    /// <summary>GitHub's answer about a project's releases ("latest", or "" for the list, newest first); null if it can't be had.</summary>
    async Task<JsonNode> AskAsync(Tool t, string which, CancellationToken ct)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{t.Repo}/releases{(which.Length > 0 ? "/" + which : "?per_page=10")}");
        req.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var brief = CancellationTokenSource.CreateLinkedTokenSource(ct);
        brief.CancelAfter(TimeSpan.FromSeconds(30));
        using var resp = await http.SendAsync(req, brief.Token).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) { Log.W("tools", $"{t.Name}: GitHub answered {(int)resp.StatusCode}"); return null; }
        return JsonNode.Parse(await resp.Content.ReadAsStringAsync(brief.Token).ConfigureAwait(false));
    }

    /// <summary>The newest release's version and its asset: (version, download URL, sha256, size), or null if GitHub can't be reached.</summary>
    async Task<(string, string, string, long)?> LatestAsync(Tool t, CancellationToken ct)
    {
        try
        {
            JsonNode AssetOf(JsonNode release) => (release?["assets"] as JsonArray)?.FirstOrDefault(a => t.IsAsset(a?["name"]?.ToString() ?? ""));
            var r = await AskAsync(t, "latest", ct).ConfigureAwait(false);
            if (r == null) return null;
            var asset = AssetOf(r);
            // A release is out some minutes before its files finish uploading, and one can come without a Windows
            // file at all: the newest before it that has one is as good, and waiting would leave a new user with no
            // tools (the error stopped the rest of them too)
            if (asset == null && await AskAsync(t, "", ct).ConfigureAwait(false) is JsonArray before)
            {
                Log.I("tools", $"{t.Name} {r["tag_name"]} has no Windows download yet: using the one before it");
                r = before.FirstOrDefault(x => x?["prerelease"]?.ToString() != "true" && x?["draft"]?.ToString() != "true" && AssetOf(x) != null);
                asset = AssetOf(r);
            }
            string ver = (r?["tag_name"]?.ToString() ?? "").TrimStart('v');
            if (ver.Length == 0 || asset == null) throw new ToolsException($"{t.Name}'s newest release has no Windows download.");
            string url = asset["browser_download_url"]?.ToString() ?? "";
            // only from the project's own releases on GitHub
            if (!url.StartsWith($"https://github.com/{t.Repo}/releases/download/", StringComparison.OrdinalIgnoreCase)) throw new ToolsException($"{t.Name}'s download isn't where it should be.");
            string digest = asset["digest"]?.ToString() ?? "";
            if (!digest.StartsWith("sha256:")) throw new ToolsException($"GitHub gave no checksum for {t.Name}, so it isn't installed.");
            return (ver, url, digest[7..].ToLowerInvariant(), asset["size"]?.GetValue<long>() ?? 0);
        }
        catch (ToolsException) { throw; }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { Log.W("tools", $"{t.Name}: {ex.Message}"); return null; }
    }

    /// <summary>
    /// The next piece of a download, or an error after a minute without one: HttpClient's own time limit ends once the
    /// answer begins, so a connection that went quiet halfway held everything waiting for the tools for good.
    /// </summary>
    internal static async Task<int> Read(Stream s, byte[] buf, CancellationToken ct = default)
    {
        using var brief = CancellationTokenSource.CreateLinkedTokenSource(ct);
        brief.CancelAfter(Quiet);
        try { return await s.ReadAsync(buf, brief.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new IOException("the connection went quiet"); }
    }
    internal static TimeSpan Quiet = TimeSpan.FromSeconds(60);

    async Task FetchAsync(Tool t, string ver, string url, string sha, long size, double from, double span, bool showProgress, CancellationToken ct)
    {
        string part = Path.Combine(Dir, t.Id + ".download");
        try
        {
            using (var r = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                r.EnsureSuccessStatusCode();
                long total = r.Content.Headers.ContentLength ?? size;
                await using var src = await r.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var dst = File.Create(part);
                var buf = new byte[1 << 16];
                long got = 0; double shown = -1;
                int n;
                while ((n = await Read(src, buf, ct).ConfigureAwait(false)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                    got += n;
                    double f = total > 0 ? (double)got / total : 0;
                    if (showProgress && f - shown > 0.01) { shown = f; Set($"{(FetchingUpdate ? "Updating" : "Getting")} {t.Name}… {got / 1_000_000} of {total / 1_000_000} MB", FetchingUpdate ? f : from + span * f); }
                }
            }
            string have;
            await using (var fs = File.OpenRead(part)) have = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false)).ToLowerInvariant();
            if (have != sha) throw new ToolsException($"{t.Name} didn't match its checksum, so it was thrown away.");
            // in place only once it's whole: a new file beside the old, then a swap
            string exe = Path.Combine(Dir, t.Exe), next = exe + ".new";
            if (t.ZipEntry == null) File.Move(part, next, true);
            else
            {
                using var zip = ZipFile.OpenRead(part);
                var entry = zip.Entries.FirstOrDefault(e => e.FullName.Replace('\\', '/').EndsWith("/" + t.ZipEntry, StringComparison.OrdinalIgnoreCase))
                    ?? throw new ToolsException($"{t.Name}'s download didn't contain {Path.GetFileName(t.ZipEntry)}.");
                entry.ExtractToFile(next, true);
            }
            Isola.Shared.SafeFile.ToDisk(next);
            File.Move(next, exe, true);
            installed[t.Id] = new Installed { Version = ver, Sha256 = sha, At = DateTime.Now };
            Save();
            Log.I("tools", $"{t.Name} {ver} ready ({new FileInfo(exe).Length / 1_000_000} MB, sha256 {sha[..12]}…)");
        }
        finally { try { File.Delete(part); } catch { } }
    }

    void Save()
    {
        try { Isola.Shared.SafeFile.Write(StateFile, System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(installed, ToolsJson.Default.DictionaryStringInstalled)), overwrite: true); }
        catch (Exception ex) { Log.W("tools", "couldn't save versions: " + ex.Message); }
    }

    /// <summary>Frees the space (Settings): they come back the next time something needs them, not before.</summary>
    public bool Remove()
    {
        if (Busy || InUse()) return false;
        try
        {
            long freed = Bytes;
            if (Directory.Exists(Dir)) Directory.Delete(Dir, true);
            installed.Clear();
            if (RemovedNote != null) File.WriteAllText(RemovedNote, "The download tools were removed in Settings. Isola gets them again when something needs them.");
            Set("Removed. They come back when something needs them.");
            Ui.Post(() => Removed?.Invoke(freed));
            return true;
        }
        catch (Exception ex) { Log.W("tools", "remove failed: " + ex.Message); Set("Couldn't remove them all (one may be running)."); return false; }
    }
}

[JsonSerializable(typeof(Dictionary<string, DownloadTools.Installed>))]
internal partial class ToolsJson : JsonSerializerContext { }
