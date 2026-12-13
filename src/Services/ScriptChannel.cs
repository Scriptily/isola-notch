using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Isola.App;

namespace Isola.Services;

/// <summary>A notice a script asked for: a title, an optional line under it, an icon and how long it stays.</summary>
public sealed record ScriptNotice(string Title, string Body, string Icon, double Seconds);

/// <summary>
/// Scripts post notices to the island (Settings, off by default): `Isola.exe notify "Backup done" "212 files"` from a
/// script, a scheduled task or a build. The channel is a named pipe that only this Windows account can open, and
/// Windows refuses it to other computers on the network, so there's no port and nothing anyone else can reach. Each
/// connection carries one small JSON message and gets "ok" back.
/// </summary>
public sealed class ScriptChannel : IDisposable
{
    public const int MaxBytes = 4096, MaxTitle = 80, MaxBody = 200;
    public static readonly string[] Icons = { "info", "check", "warning", "error", "bell" };

    /// <summary>The pipe's name, one per Windows account (two people signed in each get their own).</summary>
    public static string PipeName
    {
        get { if (NameForTests != null) return NameForTests; try { return "Isola-notify-" + WindowsIdentity.GetCurrent().User?.Value; } catch { return "Isola-notify"; } }
    }
    /// <summary>The tests' own pipe, so they never post to an island running on the same account.</summary>
    internal static string NameForTests;

    readonly Action<ScriptNotice> onNotice;
    readonly CancellationTokenSource stop = new();

    public ScriptChannel(Action<ScriptNotice> onNotice) { this.onNotice = onNotice; }

    /// <summary>Listens until disposed: one client at a time, each message handed to the UI thread.</summary>
    public void Start() => _ = Task.Run(Listen);

    async Task Listen()
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                // CurrentUserOnly: the pipe's access list holds this account alone, and a client running as anyone else
                // is turned away; .NET also asks Windows to refuse remote clients
                using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop.Token);
                using var read = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                var buf = new byte[MaxBytes + 1];
                int n = 0;
                while (n < buf.Length)
                {
                    int got = await pipe.ReadAsync(buf.AsMemory(n), read.Token);
                    if (got == 0) break;
                    n += got;
                    if (Array.IndexOf(buf, (byte)'\n', 0, n) >= 0) break;
                }
                var notice = n <= MaxBytes ? Parse(Encoding.UTF8.GetString(buf, 0, n)) : null;
                await pipe.WriteAsync(Encoding.UTF8.GetBytes(notice != null ? "ok\n" : "bad\n"), read.Token);
                if (notice != null) Ui.Post(() => onNotice(notice));
                Log.I("script", notice != null ? $"a notice: {notice.Title}" : $"turned away a message it couldn't read ({n} bytes)");
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception e) { Log.W("script", "channel: " + e.Message); await Task.Delay(1000); }
        }
    }

    /// <summary>
    /// One message: {"title": "...", "body": "...", "icon": "check", "seconds": 5}. Only the title is needed. Text is
    /// cut to a notice's size and stripped of control characters; an icon it doesn't know is "info"; the time is kept
    /// between 2 and 30 seconds. Anything else (not JSON, no title) is null.
    /// </summary>
    public static ScriptNotice Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json.Trim());
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object) return null;
            string Str(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            string title = Clean(Str("title"), MaxTitle);
            if (string.IsNullOrEmpty(title)) return null;
            string icon = Str("icon")?.Trim().ToLowerInvariant();
            double secs = r.TryGetProperty("seconds", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetDouble() : 5;
            return new ScriptNotice(title, Clean(Str("body"), MaxBody) ?? "", Icons.Contains(icon) ? icon : "info", Math.Clamp(double.IsFinite(secs) ? secs : 5, 2, 30));
        }
        catch (JsonException) { return null; }
    }

    static string Clean(string s, int max)
    {
        if (s == null) return null;
        var sb = new StringBuilder(Math.Min(s.Length, max));
        foreach (char ch in s)
        {
            if (sb.Length >= max) break;
            sb.Append(char.IsControl(ch) ? ' ' : ch);
        }
        return sb.ToString().Trim();
    }

    /// <summary>The message for a notice, as `Isola.exe notify` sends it.</summary>
    public static string Message(string title, string body, string icon, double seconds)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("title", title ?? "");
            if (!string.IsNullOrEmpty(body)) w.WriteString("body", body);
            if (!string.IsNullOrEmpty(icon)) w.WriteString("icon", icon);
            if (seconds > 0) w.WriteNumber("seconds", seconds);
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray()) + "\n";
    }

    /// <summary>
    /// `Isola.exe notify "Title" ["Body"] [--icon check] [--seconds 8]`, from a script: 0 shown, 1 a message the
    /// island couldn't read (no title), 2 the island isn't running or doesn't take scripts' notices (Settings).
    /// </summary>
    public static int Notify(string[] args)
    {
        var rest = new List<string>();
        string icon = null; double secs = 0;
        for (int i = 1; i < args.Length; i++)
        {
            if (args[i] == "--icon" && i + 1 < args.Length) icon = args[++i];
            else if (args[i] == "--seconds" && i + 1 < args.Length) double.TryParse(args[++i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out secs);
            else rest.Add(args[i]);
        }
        if (rest.Count == 0) return 1;
        return Send(Message(rest[0], rest.Count > 1 ? rest[1] : null, icon, secs));
    }

    /// <summary>Sends one message to the running island: 0 shown, 1 turned away, 2 nobody listening.</summary>
    public static int Send(string message, int timeoutMs = 2000)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
            pipe.Connect(timeoutMs);
            var bytes = Encoding.UTF8.GetBytes(message);
            pipe.Write(bytes);
            pipe.Flush();
            var buf = new byte[16];
            int n = pipe.Read(buf);
            return Encoding.UTF8.GetString(buf, 0, n).StartsWith("ok") ? 0 : 1;
        }
        catch (Exception) { return 2; }
    }

    public void Dispose() { stop.Cancel(); }
}
