using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Isola.App;

namespace Isola.Services;

/// <summary>
/// What changed in each release, read live from the project's GitHub releases when Settings -> About &amp;
/// Logs opens them (never in the background), so an edited release note shows as it is now. Only the
/// changelog part is kept: the VirusTotal result, download steps and checksums are left on GitHub.
/// </summary>
public sealed partial class ReleaseNotes
{
    public sealed record Section(string Heading, IReadOnlyList<string> Items);
    public sealed record Release(string Version, DateTime Date, IReadOnlyList<Section> Sections);

    readonly HttpClient http;
    readonly IClock clock;
    double fetchedAt = double.NegativeInfinity;
    int busy;

    /// <summary>Newest first; null until loaded.</summary>
    public IReadOnlyList<Release> Releases { get; private set; }
    public bool Loading => busy == 1;
    /// <summary>Why the last try failed, for the popup; null when it didn't.</summary>
    public string Error { get; private set; }
    public event Action Changed;

    public ReleaseNotes(IClock clock, HttpMessageHandler handler = null)
    {
        this.clock = clock;
        http = handler == null ? new HttpClient() : new HttpClient(handler);
        http.Timeout = TimeSpan.FromSeconds(20);
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Isola-Updater/1.0");
        http.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
    }

    /// <summary>Fetches them, unless they were fetched in the last ten minutes (or <paramref name="force"/>).</summary>
    public async Task LoadAsync(bool force = false)
    {
        if (!force && Releases != null && clock.Now - fetchedAt < 600) return;
        if (Interlocked.Exchange(ref busy, 1) == 1) return;
        Error = null;
        Ui.Post(() => Changed?.Invoke());
        try
        {
            var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Updater.Repo}/releases?per_page=30");
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var resp = await http.SendAsync(req).ConfigureAwait(false);
            if (resp.StatusCode is System.Net.HttpStatusCode.Forbidden or (System.Net.HttpStatusCode)429) throw new HttpRequestException("GitHub asked to wait a moment. Try again shortly.");
            resp.EnsureSuccessStatusCode();
            var list = Parse(await resp.Content.ReadAsStringAsync().ConfigureAwait(false));
            Releases = list; fetchedAt = clock.Now;
        }
        catch (Exception ex)
        {
            Log.W("notes", "couldn't load the release notes: " + ex.Message);
            Error = ex is HttpRequestException { Message: { } m } && m.StartsWith("GitHub") ? m : "Couldn't reach GitHub. Check your connection and try again.";
        }
        finally { Interlocked.Exchange(ref busy, 0); Ui.Post(() => Changed?.Invoke()); }
    }

    /// <summary>GitHub's list of releases, as changelogs (drafts and pre-releases left out).</summary>
    public static List<Release> Parse(string json)
    {
        var list = new List<Release>();
        if (JsonNode.Parse(json) is not JsonArray arr) return list;
        foreach (var r in arr)
        {
            if (r == null || (bool?)r["draft"] == true || (bool?)r["prerelease"] == true) continue;
            string tag = (string)r["tag_name"] ?? "";
            if (!tag.StartsWith('v')) continue;
            DateTime.TryParse((string)r["published_at"], null, System.Globalization.DateTimeStyles.AdjustToUniversal, out var date);
            list.Add(new Release(tag[1..], date, Changelog((string)r["body"] ?? "")));
        }
        return list;
    }

    [GeneratedRegex(@"\[([^\]]+)\]\([^)]*\)")] private static partial Regex Link();
    [GeneratedRegex(@"\*\*([^*]+)\*\*|__([^_]+)__")] private static partial Regex Bold();
    [GeneratedRegex(@"`([^`]+)`")] private static partial Regex Code();

    /// <summary>Markdown's links, bold and code marks taken out: the words as they read.</summary>
    internal static string Plain(string s)
    {
        s = Link().Replace(s, "$1");
        s = Bold().Replace(s, m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
        s = Code().Replace(s, "$1");
        return Regex.Replace(s, @"\s+", " ").Trim();
    }

    /// <summary>
    /// A release's notes cut to the changelog: its Added, Changed, Removed and Fixed lists. The VirusTotal
    /// section and everything after the rule (downloads, attestation, checksum) are GitHub's page only.
    /// </summary>
    public static List<Section> Changelog(string body)
    {
        var sections = new List<Section>();
        string heading = null; List<string> items = null; string item = null;
        void EndItem() { if (item != null && items != null) items.Add(Plain(item)); item = null; }
        void EndSection() { EndItem(); if (heading != null && items is { Count: > 0 }) sections.Add(new Section(heading, items)); heading = null; items = null; }
        foreach (var raw in body.Replace("\r\n", "\n").Split('\n'))
        {
            string line = raw.TrimEnd();
            if (line.Trim() == "---") break;   // the release page's footer
            if (line.StartsWith("#"))
            {
                EndSection();
                string h = Plain(line.TrimStart('#'));
                if (h.Equals("VirusTotal", StringComparison.OrdinalIgnoreCase)) break;
                heading = h; items = new List<string>();
                continue;
            }
            if (heading == null) continue;
            if (Regex.IsMatch(line, @"^\s{0,1}[-*] ")) { EndItem(); item = line.TrimStart()[2..]; }
            else if (item != null && line.Trim().Length > 0) item += " " + line.Trim();   // a wrapped line goes on
            else if (line.Trim().Length > 0) { EndItem(); item = line.Trim(); }        // a plain paragraph, as one item
            else EndItem();
        }
        EndSection();
        return sections;
    }
}
