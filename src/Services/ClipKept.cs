using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Isola.App;
using Isola.Shared;

namespace Isola.Services;

/// <summary>A clip as it's kept on disk; a picture's bytes are in a file of their own.</summary>
public sealed class KeptClip
{
    public string Id { get; set; } = "";
    public string Kind { get; set; } = "text";
    public string Text { get; set; } = "";
    public DateTime At { get; set; }
    public string Key { get; set; }
    public string File { get; set; }
    /// <summary>The app it was copied in, and its program.</summary>
    public string App { get; set; }
    public string AppPath { get; set; }
    /// <summary>Windows' own history no longer had it, so its not being there says nothing.</summary>
    public bool Own { get; set; }
}
public sealed class KeptClips
{
    /// <summary>The sign-in it was written in: Windows' own history lasts as long as that.</summary>
    public string Session { get; set; } = "";
    public List<KeptClip> Items { get; set; } = new();
}
[JsonSerializable(typeof(KeptClips))]
public partial class KeptJson : JsonSerializerContext { }

/// <summary>
/// The clipboard history kept through a restart, for those who ask for it (off as Isola comes: what's copied is often
/// private). Text and pictures, encrypted to this Windows account; never unencrypted, whatever Windows says, and with no
/// spare copy: what's deleted from the history is gone from the disk too. Written on a thread of its own a moment after
/// each copy, so a crash or a power cut loses the last second at most.
/// </summary>
public sealed partial class ClipKept
{
    /// <summary>What it may take on the disk: the oldest pictures, and past the second the oldest texts, aren't kept.</summary>
    internal const long MaxPictures = 200_000_000; internal const int MaxPicture = ClipboardHistory.MaxOneHeld; internal const int MaxText = 4_000_000, MaxOne = 1_000_000;
    static readonly byte[] Entropy = "Isola clipboard v1"u8.ToArray();

    readonly string dir, index;
    readonly object gate = new();
    List<ClipItem> next; bool wipe; Task worker = Task.CompletedTask;

    public ClipKept(string folder) { dir = folder; index = Path.Combine(dir, "clips.dat"); }

    /// <summary>This sign-in: which start of Windows, and which logon in it.</summary>
    internal static Func<string> Session = () => Downloads.BootNo() + ":" + Logon();

    static unsafe string Logon()
    {
        // TOKEN_STATISTICS: its second LUID is the logon's
        byte* s = stackalloc byte[64];
        if (!OpenProcessToken(-1, 0x8, out nint token)) return "?";
        try { return GetTokenInformation(token, 10, s, 64, out _) ? (*(ulong*)(s + 8)).ToString("x") : "?"; }
        finally { CloseHandle(token); }
    }
    [LibraryImport("advapi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool OpenProcessToken(nint process, uint access, out nint token);
    [LibraryImport("advapi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static unsafe partial bool GetTokenInformation(nint token, int what, byte* into, int size, out int needed);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool CloseHandle(nint h);

    // ---- reading ---------------------------------------------------------------------------------------------------

    /// <summary>What was kept, newest first; empty when there's nothing or it can't be read.</summary>
    public List<ClipItem> Read()
    {
        var items = new List<ClipItem>();
        try
        {
            if (Get(index) is not { } b || JsonSerializer.Deserialize(Encoding.UTF8.GetString(b), KeptJson.Default.KeptClips) is not { } kept) return items;
            bool same = kept.Session == Session();
            foreach (var k in kept.Items)
            {
                var ci = new ClipItem { Id = k.Id, Kind = k.Kind, Text = k.Text ?? "", At = k.At, PinKey = k.Key, WindowsHad = same && !k.Own, From = k.App == null ? null : new(k.App, k.AppPath) };
                if (k.Kind == "image")
                {
                    if (Picture(k.File) is not { } whole) continue;
                    ClipboardHistory.Slim(ci, whole, () => Task.Run(() => Picture(k.File)));
                    ci.PinKey = k.Key; ci.Size = whole.Length;
                    if (ci.Image == null) continue;
                    ci.OnDisk = true;
                }
                items.Add(ci);
            }
        }
        catch (Exception ex) { Log.W("clip", "the kept history can't be read, starting empty: " + ex.Message); }
        return items;
    }

    internal byte[] Picture(string file)
    {
        try { return file == null ? null : Get(Path.Combine(dir, Path.GetFileName(file))); }
        catch (Exception ex) { Log.W("clip", "a kept picture can't be read: " + ex.Message); return null; }
    }

    static byte[] Get(string path) => File.Exists(path) ? Vault.Unprotect(File.ReadAllBytes(path), Entropy) : null;
    static bool Put(string path, byte[] bytes)
    {
        if (Vault.Protect(bytes, Entropy) is not { } b) { Log.W("clip", "Windows wouldn't encrypt a clip, so it isn't kept"); return false; }
        SafeFile.Write(path, b, overwrite: true); return true;
    }

    // ---- writing ---------------------------------------------------------------------------------------------------

    public void Save(IEnumerable<ClipItem> items) { var list = items.Where(Keeps).ToList(); lock (gate) { next = list; wipe = false; Start(); } }
    /// <summary>All of it off the disk.</summary>
    public void Wipe() { lock (gate) { next = null; wipe = true; Start(); } }
    void Start() { if (worker.IsCompleted) worker = Task.Run(Work); }

    internal static bool Keeps(ClipItem i) => i.Kind == "text" && i.Text.Length is > 0 and <= MaxOne || i.Kind == "image" && i.Image != null;

    async Task Work()
    {
        while (true)
        {
            List<ClipItem> list; bool gone;
            lock (gate)
            {
                (list, next, gone, wipe) = (next, null, wipe, false);
                if (list == null && !gone) { worker = Task.CompletedTask; return; }
            }
            try { if (gone) { if (Directory.Exists(dir)) Directory.Delete(dir, true); } else await Write(list).ConfigureAwait(false); }
            catch (Exception ex) { Log.W("clip", (gone ? "the kept history couldn't be deleted: " : "the history couldn't be kept: ") + ex.Message); }
        }
    }

    async Task Write(List<ClipItem> list)
    {
        Directory.CreateDirectory(dir);
        var kept = new KeptClips { Session = Session() };
        long pictures = 0; int text = 0;
        foreach (var i in list)
        {
            var k = new KeptClip { Id = i.Id, Kind = i.Kind, Text = i.Text, At = i.At, App = i.From?.Name, AppPath = i.From?.Path, Own = !i.WindowsHad };
            if (i.Kind == "image")
            {
                k.Key = ClipPins.KeyOf(i);
                k.File = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(k.Key)))[..32] + ".pic";
                string path = Path.Combine(dir, k.File);
                if (!File.Exists(path))
                {
                    byte[] whole = null;
                    try { if (i.Whole != null) whole = await i.Whole().ConfigureAwait(false); } catch { }
                    if (ClipPins.Packed(whole ?? i.Image, MaxPicture) is not { } packed || !Put(path, packed)) continue;
                }
                i.Size = (int)new FileInfo(path).Length;
                if ((pictures += i.Size) > MaxPictures) continue;
                // from here on it's read from here: Windows forgets it once it falls off the end of its own list
                if (i.Whole is { } was && !i.OnDisk) { i.OnDisk = true; string file = k.File; i.Whole = async () => Picture(file) ?? await was().ConfigureAwait(false); i.Held = null; }
            }
            else if ((text += i.Text.Length) > MaxText) continue;
            kept.Items.Add(k);
        }
        Put(index, JsonSerializer.SerializeToUtf8Bytes(kept, KeptJson.Default.KeptClips));
        // the pictures no longer in it, once nothing points to them
        var used = kept.Items.Select(k => k.File).Where(f => f != null).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var f in Directory.EnumerateFiles(dir))
            if (Path.GetFileName(f) is var n && n != Path.GetFileName(index) && !used.Contains(n)) try { File.Delete(f); } catch { }
    }

    /// <summary>Waits for what was saved to be on the disk (closing, signing out).</summary>
    public bool Flush(int milliseconds = 3000)
    {
        long until = Environment.TickCount64 + milliseconds;
        while (true)
        {
            Task t; lock (gate) { if (next == null && !wipe && worker.IsCompleted) return true; t = worker; }
            long left = until - Environment.TickCount64; if (left <= 0) return false;
            t.Wait((int)Math.Min(left, 50));
        }
    }
}
