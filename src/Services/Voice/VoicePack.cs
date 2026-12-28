using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using Isola.App;

namespace Isola.Services.Voice;

/// <summary>
/// The announcing voices' files, fetched only once announcing is turned on and only for the voices picked: about
/// 31 MB for the first one in English, half a megabyte for each further voice, 18 to 23 MB for another language. From
/// where their makers publish them (Hugging Face and PyPI), at one fixed version, each checked against the SHA-256
/// in assets/voices.txt (made by tools/voices/make.py) or thrown away. A file inside a package is fetched by its
/// place in it, not the package.
/// </summary>
public sealed class VoicePack
{
    internal sealed record Item(string Group, string To, string Url, long Offset, long Packed, long Size, string Sha);

    readonly HttpClient http;
    readonly Item[] items;
    public string Dir { get; }
    public event Action Changed;
    /// <summary>What went wrong last, in words for Settings; empty when nothing did.</summary>
    public string Problem { get; private set; } = "";
    /// <summary>0..1 of what's being fetched, else -1.</summary>
    public double Progress { get; private set; } = -1;
    public bool Busy { get; private set; }
    public long Got { get; private set; }
    public long Total { get; private set; }
    CancellationTokenSource stop;

    public VoicePack(string dir, HttpMessageHandler handler = null, string catalog = null)
    {
        Dir = dir;
        http = handler == null ? new HttpClient() : new HttpClient(handler);
        http.Timeout = TimeSpan.FromMinutes(15);
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Isola-Voices/1.0");
        items = Read(catalog ?? Embedded());
    }

    static string Embedded()
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("voices.txt");
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }
    static Item[] Read(string text) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r').Split('\t'))
        .Select(p => new Item(p[0], p[1], p[2], long.Parse(p[3]), long.Parse(p[4]), long.Parse(p[5]), p[6])).ToArray();

    string PathOf(Item i) => Path.Combine(Dir, i.To.Replace('/', '\\'));
    /// <summary>There, and whole: each is put in place only once it's checked, so its size is enough to look at.</summary>
    bool Here(Item i) { try { return new FileInfo(PathOf(i)) is { Exists: true } f && f.Length == i.Size; } catch { return false; } }
    IEnumerable<Item> Needs(VoiceInfo v) => items.Where(i => i.Group == "base" || i.Group == v.Language || i.Group == v.Language + "/" + v.Key);

    readonly Dictionary<string, bool> ready = new();
    /// <summary>A voice can speak now. Remembered: Settings asks each frame.</summary>
    public bool Has(VoiceInfo v)
    {
        lock (ready) { if (ready.TryGetValue(v.Key, out bool r)) return r; return ready[v.Key] = Needs(v).All(Here); }
    }
    void Forget() { lock (ready) { ready.Clear(); spare = (null, 0); } }

    (string key, long bytes) spare;
    /// <summary>What <see cref="Keep"/> would free: downloaded, and not for any of these voices.</summary>
    public long Spare(IReadOnlyList<VoiceInfo> voices)
    {
        string key = string.Join(" ", voices.Select(v => v.Key));
        lock (ready) if (spare.key == key) return spare.bytes;
        var keep = voices.SelectMany(Needs).Select(i => i.To).ToHashSet();
        long n = items.Where(i => !keep.Contains(i.To) && Here(i)).Sum(i => i.Size);
        lock (ready) spare = (key, n);
        return n;
    }

    /// <summary>All of what these voices take to download, here already or not.</summary>
    public long Size(IEnumerable<VoiceInfo> voices) => voices.SelectMany(Needs).Distinct().Sum(i => i.Packed);

    /// <summary>What's still to download for these voices, in bytes.</summary>
    public long Missing(IEnumerable<VoiceInfo> voices) => voices.SelectMany(Needs).Distinct().Where(i => !Here(i)).Sum(i => i.Packed);

    long Bytes { get { try { return Directory.Exists(Dir) ? new DirectoryInfo(Dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0; } catch { return 0; } } }

    void Tell() => Ui.Post(() => Changed?.Invoke());

    List<VoiceInfo> wanted = new();
    Task running = Task.CompletedTask; bool again;

    /// <summary>Gets what these voices still need. Asked again while it's at it, it goes on with the new list. On the island's thread.</summary>
    public Task Get(IReadOnlyList<VoiceInfo> voices)
    {
        wanted = voices.ToList();
        if (Busy) { again = stop.IsCancellationRequested; return running; }   // stopped a moment ago and wanted after all: from the start once it has
        if (wanted.All(Has)) { Problem = ""; return Task.CompletedTask; }
        Busy = true; Problem = ""; Got = 0; Total = Missing(wanted); Progress = 0;
        var cancel = stop = new CancellationTokenSource();
        Log.I("voice", $"getting {string.Join(", ", wanted.Select(v => v.Key))} ({Total / 1_000_000.0:0.0} MB)");
        Tell();
        return running = Task.Run(() => Fetch(cancel.Token));
    }

    async Task Fetch(CancellationToken ct)
    {
        string problem = "";
        try
        {
            // read again each time around: another voice picked meanwhile joins in
            while (wanted.SelectMany(Needs).Distinct().FirstOrDefault(i => !Here(i)) is { } next)
            {
                long before = Got;
                await FetchOne(next, ct).ConfigureAwait(false);
                Got = before + next.Packed;
                Total = Got + Missing(wanted);
                Progress = Total > 0 ? (double)Got / Total : 1;
                Tell();
            }
            Log.I("voice", $"voices ready ({Got / 1_000_000.0:0.0} MB fetched)");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { Log.I("voice", "stopped getting the voices"); }
        catch (Exception ex)
        {
            Log.W("voice", "getting the voices failed: " + ex.Message);
            problem = ex is Wrong ? "The download didn't match what it should be, so it was thrown away. Try again later"
                : ex is IOException && (ex.HResult & 0xFFFF) is 112 or 39 ? "There isn't enough room on the drive"
                : ex is UnauthorizedAccessException ? "Windows wouldn't let Isola save it" : "Couldn't download it. Check your connection and try again";
        }
        Ui.Post(() => { Busy = false; Progress = -1; Problem = problem; Forget(); if (again) { again = false; Get(wanted); } else Changed?.Invoke(); });
    }

    sealed class Wrong(string m) : Exception(m);

    async Task FetchOne(Item i, CancellationToken ct)
    {
        string to = PathOf(i), part = to + Shared.SafeFile.Part;
        Directory.CreateDirectory(Path.GetDirectoryName(to));
        try
        {
            using var ask = new HttpRequestMessage(HttpMethod.Get, i.Url);
            ask.Headers.Range = new RangeHeaderValue(i.Offset, i.Offset + i.Packed - 1);
            using var r = await http.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            r.EnsureSuccessStatusCode();
            await using var body = await r.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            var piece = new Piece(body, i.Packed, n => Step(n));
            // a server (or a proxy between) that sends the whole file anyway: up to the part wanted is passed over
            if (r.StatusCode != HttpStatusCode.PartialContent) await piece.Skip(i.Offset, ct).ConfigureAwait(false);
            else if (r.Content.Headers.ContentRange is { From: { } from } && from != i.Offset) throw new Wrong("another part than the one asked for");
            using var sum = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long size = 0;
            await using (var o = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.Read))
            {
                await using Stream plain = i.Packed == i.Size ? piece : new DeflateStream(piece, CompressionMode.Decompress);
                var buf = new byte[1 << 16];
                for (int n; (n = await plain.ReadAsync(buf, ct).ConfigureAwait(false)) > 0;)
                {
                    if ((size += n) > i.Size) throw new Wrong(i.To + " is longer than it should be");
                    sum.AppendData(buf, 0, n);
                    await o.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                }
            }
            if (size != i.Size || Convert.ToHexString(sum.GetHashAndReset()).ToLowerInvariant() != i.Sha) throw new Wrong(i.To + " doesn't match its checksum");
            Shared.SafeFile.ToDisk(part);
            File.Move(part, to, true);
        }
        catch (InvalidDataException ex) { throw new Wrong(i.To + ": " + ex.Message); }
        finally { try { File.Delete(part); } catch { } }
    }

    long told;
    void Step(int n)
    {
        Got += n;
        double p = Total > 0 ? Math.Min(1, (double)Got / Total) : 0;
        Progress = p;
        long now = Environment.TickCount64;
        if (now - told > 100) { told = now; Tell(); }
    }

    /// <summary>As much of a download as was asked for, a quiet connection given up on (<see cref="DownloadTools.Read"/>).</summary>
    sealed class Piece(Stream from, long left, Action<int> step) : Stream
    {
        long left = left;
        public async Task Skip(long n, CancellationToken ct)
        {
            var buf = new byte[1 << 16];
            while (n > 0)
            {
                int k = await DownloadTools.Read(from, n < buf.Length ? new byte[n] : buf, ct).ConfigureAwait(false);
                if (k == 0) throw new IOException("the download ended early");
                n -= k;
            }
        }
        public override async ValueTask<int> ReadAsync(Memory<byte> to, CancellationToken ct = default)
        {
            if (left <= 0 || to.Length == 0) return 0;
            var buf = new byte[Math.Min(to.Length, left)];
            int n = await DownloadTools.Read(from, buf, ct).ConfigureAwait(false);
            if (n == 0) throw new IOException("the download ended early");
            buf.AsMemory(0, n).CopyTo(to); left -= n; step(n);
            return n;
        }
        public override Task<int> ReadAsync(byte[] b, int o, int n, CancellationToken ct) => ReadAsync(b.AsMemory(o, n), ct).AsTask();
        public override int Read(byte[] b, int o, int n) => ReadAsync(b.AsMemory(o, n)).AsTask().GetAwaiter().GetResult();
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException(); public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { } public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
        public override void SetLength(long v) => throw new NotSupportedException(); public override void Write(byte[] b, int o, int n) => throw new NotSupportedException();
    }

    public void Stop() { try { stop?.Cancel(); } catch { } }

    /// <summary>
    /// Reads these voices' files again and removes any that isn't what was downloaded: damaged on the disk, or taken
    /// or emptied by a cleaner or an antivirus since. Whether any is missing now.
    /// </summary>
    public Task<bool> Check(IReadOnlyList<VoiceInfo> voices) => Task.Run(() =>
    {
        bool missing = false;
        foreach (var i in voices.SelectMany(Needs).Distinct())
            try
            {
                if (Here(i)) { using var f = File.OpenRead(PathOf(i)); if (Convert.ToHexString(SHA256.HashData(f)).Equals(i.Sha, StringComparison.OrdinalIgnoreCase)) continue; }
                missing = true;
                Log.W("voice", i.To + " is damaged or gone");
                if (File.Exists(PathOf(i))) File.Delete(PathOf(i));
            }
            catch (Exception ex) { Log.W("voice", $"couldn't check {i.To}: {ex.Message}"); }
        if (missing) { Forget(); Tell(); }
        return missing;
    });

    /// <summary>Frees what the voices not in this list use: a language nobody reads, or all of it. The helper has to be closed first.</summary>
    public long Keep(IReadOnlyList<VoiceInfo> voices)
    {
        if (Busy) return 0;
        long before = Bytes;
        var keep = voices.SelectMany(Needs).Select(i => i.To).ToHashSet();
        int left = 0; string why = "";
        // each on its own: a language never downloaded has no folder, deleting in one that isn't there is an error, and
        // that stopped it at the first of them with every file after it still there, however often it was asked
        foreach (var i in items)
        {
            if (keep.Contains(i.To)) continue;
            try { if (File.Exists(PathOf(i))) File.Delete(PathOf(i)); }
            catch (Exception ex) { left++; why = ex.Message; }
        }
        try
        {
            if (voices.Count == 0 && left == 0) { if (Directory.Exists(Dir)) Directory.Delete(Dir, true); }
            else if (Directory.Exists(Dir))
                foreach (var d in Directory.GetDirectories(Dir, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
                    if (!Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d);
        }
        catch (Exception ex) { why = ex.Message; }
        Forget(); Tell();
        long freed = Math.Max(0, before - Bytes);
        if (why.Length > 0) Log.W("voice", $"removed voices ({freed / 1e6:0.0} MB), {left} files left: {why}"); else Log.I("voice", $"removed voices ({freed / 1e6:0.0} MB)");
        return freed;
    }
}
