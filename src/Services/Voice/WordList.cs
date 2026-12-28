using System.Buffers;
using System.Text;
using System.Text.Json;

namespace Isola.Services.Voice;

/// <summary>
/// A pronunciation dictionary (a JSON object of word to phonemes, or to a few of them by part of speech), read where
/// it lies: the file's bytes and a table of where each word is. Three of them as ordinary dictionaries took over a
/// second and 60 MB to load; like this it's a few milliseconds and little more than the files themselves.
/// </summary>
internal sealed class WordList
{
    readonly byte[] json;
    readonly int[] at;     // where each word's opening quote is, by its hash; -1: free
    readonly int mask;

    public WordList(string file)
    {
        json = File.ReadAllBytes(file);
        var found = new List<int>(130_000);
        var r = new Utf8JsonReader(json);
        while (r.Read()) if (r.TokenType == JsonTokenType.PropertyName && r.CurrentDepth == 1) found.Add((int)r.TokenStartIndex);
        int size = 1; while (size < found.Count * 2) size *= 2;
        mask = size - 1; at = new int[size]; Array.Fill(at, -1);
        foreach (int p in found)
        {
            int i = Hash(Key(p)) & mask;
            while (at[i] >= 0) i = (i + 1) & mask;
            at[i] = p;
        }
    }

    /// <summary>The word as it's written in the file, between its quotes (none of these files escapes anything in a word).</summary>
    ReadOnlySpan<byte> Key(int start) { var from = json.AsSpan(start + 1); return from[..from.IndexOf((byte)'"')]; }

    static int Hash(ReadOnlySpan<byte> s) { uint h = 2166136261; foreach (byte b in s) h = (h ^ b) * 16777619; return (int)(h ^ h >> 15); }

    int Find(string word)
    {
        byte[] buf = ArrayPool<byte>.Shared.Rent(word.Length * 3);
        try
        {
            var key = buf.AsSpan(0, Encoding.UTF8.GetBytes(word, buf));
            for (int i = Hash(key) & mask; at[i] >= 0; i = (i + 1) & mask) if (Key(at[i]).SequenceEqual(key)) return at[i];
            return -1;
        }
        finally { ArrayPool<byte>.Shared.Return(buf); }
    }

    public bool Has(string word) => Find(word) >= 0;

    /// <summary>
    /// How a word is said, or null. One said differently by what it is ("record") has several: <paramref name="kinds"/>
    /// are the parts of speech to look for, the closest first, before its usual one. A kind listed as null means "spell
    /// it out" (AM, the station): <paramref name="spell"/> says so.
    /// </summary>
    public string Say(string word, ReadOnlySpan<string> kinds, out bool spell)
    {
        spell = false;
        int p = Find(word);
        if (p < 0) return null;
        return Value(json, p + Key(p).Length + 2, kinds, out spell);
    }

    static string Value(byte[] json, int from, ReadOnlySpan<string> kinds, out bool spell)
    {
        spell = false;
        while (json[from] is (byte)':' or (byte)' ' or (byte)'\n' or (byte)'\r' or (byte)'\t') from++;
        var r = new Utf8JsonReader(json.AsSpan(from), isFinalBlock: false, default);   // one value out of the middle of the file
        r.Read();
        if (r.TokenType == JsonTokenType.String) return r.GetString();
        string usual = null, best = null; int rank = int.MaxValue; bool none = false;
        while (r.Read() && r.TokenType == JsonTokenType.PropertyName)
        {
            string kind = r.GetString(); r.Read();
            string said = r.TokenType == JsonTokenType.String ? r.GetString() : null;
            if (kind == "DEFAULT") usual = said;
            for (int i = 0; i < kinds.Length && i < rank; i++) if (kinds[i] == kind) { rank = i; best = said; none = said == null; }
        }
        if (rank == int.MaxValue) return usual;
        spell = none;
        return best;
    }
}
