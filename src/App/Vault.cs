using System.Runtime.InteropServices;
using System.Text;

namespace Isola.Shared;

/// <summary>
/// Isola's files on disk, sealed for the signed-in Windows user: settings (with the Home Assistant address and
/// token), the Spotify sign-in, notes, the shelf's list, downloads, the timer and the rest of what Isola keeps.
/// Windows' data protection (DPAPI) encrypts each file with a key tied to the user's sign-in, so the files are
/// unreadable to other accounts, on another computer, or attached to a bug report; each sealed file also carries
/// Windows' integrity check, so one changed on disk is refused instead of half read.
/// <para>
/// A plain file (from an older Isola, or written by a tool) is still read, and sealed the next time it's saved;
/// <see cref="SealInPlace"/> seals the old ones at start. If Windows ever refuses to seal, the file is written plain
/// rather than not at all: losing a setting would be worse. One that can't be opened (sealed by another user or
/// computer) is set aside as <c>.unreadable</c>, never overwritten.
/// </para>
/// </summary>
public static partial class Vault
{
    static readonly byte[] Magic = "ISOLA-SEALED-1\n"u8.ToArray();
    static readonly byte[] Entropy = "Isola data v1"u8.ToArray();

    /// <summary>Where a problem is reported (the app's log, or the installer's).</summary>
    public static Action<string> Warn = _ => { };

    [StructLayout(LayoutKind.Sequential)] struct Blob { public int Size; public nint Data; }
    [LibraryImport("crypt32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptProtectData(ref Blob input, nint description, ref Blob entropy, nint reserved, nint prompt, int flags, out Blob output);
    [LibraryImport("crypt32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptUnprotectData(ref Blob input, nint description, ref Blob entropy, nint reserved, nint prompt, int flags, out Blob output);
    [LibraryImport("kernel32.dll")] private static partial nint LocalFree(nint h);

    /// <summary>The bytes encrypted for this user, or null if Windows refused.</summary>
    public static unsafe byte[] Protect(byte[] data, byte[] entropy) => Transform(data, entropy, true);
    /// <summary>The bytes decrypted, or null if they weren't sealed for this user here, or were changed.</summary>
    public static unsafe byte[] Unprotect(byte[] data, byte[] entropy) => Transform(data, entropy, false);

    static unsafe byte[] Transform(byte[] data, byte[] ent, bool protect)
    {
        if (data.Length == 0) return protect ? Array.Empty<byte>() : null;
        fixed (byte* d = data) fixed (byte* e = ent)
        {
            var input = new Blob { Size = data.Length, Data = (nint)d };
            var entropy = new Blob { Size = ent.Length, Data = (nint)e };
            bool ok = protect
                ? CryptProtectData(ref input, 0, ref entropy, 0, 0, 0x1 /* no UI */, out var output)
                : CryptUnprotectData(ref input, 0, ref entropy, 0, 0, 0x1, out output);
            if (!ok) return null;
            try { var r = new byte[output.Size]; Marshal.Copy(output.Data, r, 0, output.Size); return r; }
            finally { LocalFree(output.Data); }
        }
    }

    public static bool IsSealed(byte[] b) => b.Length >= Magic.Length && b.AsSpan(0, Magic.Length).SequenceEqual(Magic);

    /// <summary>Whether the file on disk is sealed (false for a missing or plain one).</summary>
    public static bool IsSealed(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            using var f = File.OpenRead(path);
            var head = new byte[Magic.Length];
            return f.Read(head, 0, head.Length) == head.Length && IsSealed(head);
        }
        catch { return false; }
    }

    /// <summary>The text sealed: the marker, then Windows' encrypted copy. Plain if Windows refuses.</summary>
    public static byte[] Seal(string text)
    {
        var plain = Encoding.UTF8.GetBytes(text ?? "");
        var enc = Protect(plain, Entropy);
        if (enc == null) { Warn("Windows wouldn't encrypt a file; it was saved unencrypted"); return plain; }
        var r = new byte[Magic.Length + enc.Length];
        Magic.CopyTo(r, 0); enc.CopyTo(r, Magic.Length);
        return r;
    }

    /// <summary>The text of a file's bytes: opened if sealed, as it is if plain. Null if sealed but not openable here.</summary>
    public static string Open(byte[] b)
    {
        if (!IsSealed(b))
        {
            // plain: skip a byte order mark, as File.ReadAllText would
            int skip = b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF ? 3 : 0;
            return Encoding.UTF8.GetString(b, skip, b.Length - skip);
        }
        if (b.Length == Magic.Length) return "";   // an empty text: Windows has nothing to encrypt
        var dec = Unprotect(b[Magic.Length..], Entropy);
        return dec == null ? null : Encoding.UTF8.GetString(dec);
    }

    /// <summary>
    /// A file's text, sealed or plain; null if there's no file. One that can't be opened (sealed for another user or
    /// computer, or damaged) is moved aside as <c>.unreadable</c> and reads as missing, so Isola starts fresh
    /// instead of failing, and the old file is kept. So is one a power cut left empty or full of zeros. Where the file
    /// before it was kept (<see cref="Kept"/>), that one is used instead of starting fresh.
    /// </summary>
    public static string ReadText(string path)
    {
        if (!File.Exists(path)) return null;
        var text = Whole(path);
        if (text != null)
        {
            // it reads, so it's the one to fall back on from here (and what was deleted from it since is gone from both)
            if (File.Exists(path + Kept)) Keep(path);
            return text;
        }
        try { File.Move(path, path + ".unreadable", true); } catch { }
        try { if (File.Exists(path + Kept)) text = Whole(path + Kept); } catch { }
        if (text == null) { Warn($"{Path.GetFileName(path)} can't be opened on this account or computer: set aside, starting fresh"); return null; }
        Warn($"{Path.GetFileName(path)} was damaged: set aside, and the one saved before it is used");
        try { WriteText(path, text); } catch (Exception ex) { Warn($"{Path.GetFileName(path)}: {ex.Message}"); }
        return text;
    }

    /// <summary>A file's text; null when it can't be opened, or has nothing but zeros in it.</summary>
    static string Whole(string path)
    {
        var b = ReadBytes(path);
        return b.AsSpan().IndexOfAnyExcept((byte)0) < 0 ? null : Open(b);
    }

    /// <summary>The file as it was before its last save: its name and this.</summary>
    public const string Kept = ".bak";

    /// <summary>
    /// The file as it is now also under its <see cref="Kept"/> name: a second name for the same contents, so it costs
    /// nothing, and a save (a new file taking the first name) leaves it as it was. Never a plain one.
    /// </summary>
    static void Keep(string path)
    {
        try
        {
            if (!IsSealed(path)) return;
            File.Delete(path + Kept);
            if (!CreateHardLinkW(path + Kept, path, 0)) File.Copy(path, path + Kept, true);   // a drive without second names
        }
        catch { }
    }
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateHardLinkW(string name, string existing, nint security);

    /// <summary>
    /// The file's bytes, tried again for a second while something else has it (an antivirus or a backup reading it as
    /// Isola starts): refused once, the settings came up as defaults, and the next one changed saved those over them.
    /// </summary>
    static byte[] ReadBytes(string path)
    {
        for (int tries = 0; ; tries++)
            try
            {
                using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var b = new byte[f.Length];
                f.ReadExactly(b);
                return b;
            }
            catch (Exception ex) when (ex is IOException and not FileNotFoundException or UnauthorizedAccessException && tries < Tries) { Thread.Sleep(Again); }
    }
    internal const int Tries = 10, Again = 100;

    /// <summary>The file's lines (empty if there's none).</summary>
    public static string[] ReadLines(string path) =>
        ReadText(path) is { } t ? t.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToArray() : Array.Empty<string>();

    /// <summary>
    /// Writes the text sealed, through a temporary file, so a crash mid-save never leaves half a file. The new file is
    /// on the disk itself before it takes the old one's place: the swap is remembered by Windows at once and the
    /// contents later, so a PC switched off in between came back with a file of the right size full of zeros.
    /// A disk that takes longer than <see cref="Patience"/> ms isn't waited for (settings are saved from the island's
    /// own thread); the file is then no worse off than any other Windows still has to write.
    /// With <paramref name="keep"/>, the one it replaces stays as <see cref="Kept"/>, to go back to.
    /// </summary>
    public static void WriteText(string path, string text, bool keep = false, int patience = Patience)
    {
        string tmp = path + ".tmp";
        var b = Seal(text);
        using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.Read | FileShare.Delete, 1))
        {
            try { f.Write(b); f.Flush(); }
            catch { try { File.Delete(tmp); } catch { } throw; }   // a full disk: half a file only takes more of it
            if (!SafeFile.Push(f.SafeFileHandle, patience)) Warn($"{Path.GetFileName(path)}: the disk was slow; saved without waiting for it");
        }
        if (keep && File.Exists(path)) Keep(path);
        for (int tries = 0; ; tries++)
            try { File.Move(tmp, path, true); return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && tries < 4) { Thread.Sleep(25); }   // being read by something
    }
    internal const int Patience = 250;
    /// <summary>Pushes a file through Windows' cache to the disk itself (tests stand in for a slow one).</summary>
    internal static Action<Microsoft.Win32.SafeHandles.SafeFileHandle> ToDisk = RandomAccess.FlushToDisk;

    public static void WriteLines(string path, IEnumerable<string> lines) => WriteText(path, string.Join("\n", lines) + "\n");

    /// <summary>Seals a plain file where it is (one from before files were sealed). True if it was plain and now isn't.</summary>
    public static bool SealInPlace(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            var b = File.ReadAllBytes(path);
            if (IsSealed(b)) return false;
            WriteText(path, Open(b));
            return IsSealed(path);
        }
        catch (Exception ex) { Warn($"couldn't encrypt {Path.GetFileName(path)}: {ex.Message}"); return false; }
    }
}
