using System.Security.Cryptography;
using System.Text;

namespace Isola.Services;

/// <summary>
/// Reports to the hub are signed, so it takes only what a released build sends: reading this code isn't enough to send
/// it anything. The key isn't in the source. build.ps1 makes one for the version it builds (tools\report-key.ps1) and
/// compiles it in; a build made without it can't send feedback or crash reports, and says so.
/// </summary>
static partial class Signed
{
    public const string Header = "x-report-signature";

    /// <summary>Filled in by the file the build makes: the version, and its key in two halves that only mean something together.</summary>
    static partial void Built(ref string version, ref byte[] a, ref byte[] b);

    static readonly (string version, byte[] key) built = Load();
    static (string, byte[]) Load()
    {
        string v = null; byte[] a = null, b = null;
        Built(ref v, ref a, ref b);
        if (v == null || a == null || b == null || a.Length != 32 || b.Length != 32) return default;
        var k = new byte[32];
        for (int i = 0; i < k.Length; i++) k[i] = (byte)(a[i] ^ b[i]);
        return (v, k);
    }

    /// <summary>Set by tests in place of the build's key; (null, null) for a build without one.</summary>
    internal static (string version, byte[] key)? Instead;
    static (string version, byte[] key) Key => Instead ?? built;

    /// <summary>This build can send reports.</summary>
    public static bool Can => Key.key != null;

    /// <summary>"version:signature" for this body at this address: neither can be changed, or used for another, without the key.</summary>
    internal static string For(string path, string body)
    {
        var (version, key) = Key;
        return version + ":" + Convert.ToHexStringLower(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(path + "\n" + body)));
    }

    /// <summary>A signed POST of this JSON (unsigned without a key: the hub refuses it).</summary>
    public static HttpRequestMessage Post(string endpoint, string json)
    {
        var r = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        if (Can) r.Headers.TryAddWithoutValidation(Header, For(r.RequestUri.AbsolutePath, json));
        return r;
    }
}
