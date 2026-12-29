using System.Diagnostics;
using System.Text;
using System.Threading.Channels;
using Isola.App;
using Isola.Native;

namespace Isola.Services.Voice;

/// <summary>
/// The helper process that speaks: Isola.exe started once more, with the model in it, by <see cref="VoiceClient"/>.
/// Requests come one a line on its input; sound goes back on its output. It ends when Isola does, or after a while
/// with nothing to say, and Windows has all of its memory back.
/// <para>In: "id, tab, language, tab, voice, tab, text", or "id" and nothing else, which cancels that one; an empty text only loads the
/// language. Out: id, a number of samples and those (16-bit, 24 kHz, mono), 0 samples at the end of one; below 0, that
/// many bytes of what went wrong.</para>
/// </summary>
public static class VoiceHost
{
    public const string Verb = "--voice";
    /// <summary>How long it waits for more to say: notifications come in bunches, and starting takes half a second or more.</summary>
    internal const int IdleMs = 90_000;
    /// <summary>No announcement goes on longer than this, whatever was asked for.</summary>
    internal const double LongestSeconds = 12;

    public static int Run(string dir)
    {
        var from = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        var to = new BinaryWriter(Console.OpenStandardOutput());
        var asked = Channel.CreateUnbounded<string[]>();
        var canceled = new HashSet<int>();
        new Thread(() =>
        {
            try
            {
                for (string l; (l = from.ReadLine()) != null;)
                {
                    var p = l.Split('\t', 4);
                    if (p.Length == 1) { if (int.TryParse(p[0], out int id)) lock (canceled) canceled.Add(id); }
                    else asked.Writer.TryWrite(p);
                }
            }
            catch { }
            Environment.Exit(0);   // Isola is gone, or done with it
        }) { IsBackground = true }.Start();

        void Send(int id, ReadOnlySpan<byte> data, int n) { to.Write(id); to.Write(n); to.Write(data); to.Flush(); }
        Speaker speaker = null;
        while (true)
        {
            using var idle = new CancellationTokenSource(IdleMs);
            string[] p;
            try { p = asked.Reader.ReadAsync(idle.Token).AsTask().GetAwaiter().GetResult(); }
            catch { return 0; }
            int id = int.Parse(p[0]);
            bool Stop() { lock (canceled) return canceled.Contains(id); }
            try
            {
                if (Stop()) { Send(id, default, 0); continue; }
                // two threads: twice as fast as one, and more would hardly help while taking the PC from what's being done on it
                speaker ??= new Speaker(dir, Math.Clamp(Environment.ProcessorCount / 2, 1, 2));
                if (p[3].Length == 0) { speaker.Load(p[1]); Send(id, default, 0); continue; }
                double said = 0;
                foreach (var f in speaker.Say(p[1], p[2], p[3], () => Stop() || said > LongestSeconds))
                {
                    if (Stop()) break;
                    var pcm = new byte[f.Length * 2];
                    for (int i = 0; i < f.Length; i++) BitConverter.TryWriteBytes(pcm.AsSpan(i * 2), (short)(f[i] * 32767));
                    Send(id, pcm, f.Length);
                    said += f.Length / (double)Speaker.Rate;
                }
                Send(id, default, 0);
            }
            catch (IOException) when (speaker != null) { return 0; }   // nobody is listening any more
            catch (Exception ex) { var why = Encoding.UTF8.GetBytes(ex.GetType().Name + ": " + ex.Message); Send(id, why, -why.Length); }
        }
    }
}

/// <summary>What the announcements are said by: the helper process, or a stand-in in tests.</summary>
public interface ISpeaker
{
    /// <summary>
    /// Has a text made. <paramref name="piece"/> gets the sound as it's ready (24 kHz, mono), <paramref name="over"/> says it's all there (or failed), both on
    /// the island's thread. An empty text only gets a language ready. Returns what <see cref="Cancel"/> takes.
    /// </summary>
    int Make(string language, string voice, string text, Action<short[]> piece, Action<bool> over);
    void Cancel(int id);
    /// <summary>What was asked for never came: whatever makes it has to start over.</summary>
    void Stuck() { }
}

/// <summary>Starts the helper when there's something to say and passes on what it makes.</summary>
public sealed class VoiceClient : ISpeaker
{
    readonly string dir;
    sealed class Asked { public string Line; public Action<short[]> Piece; public Action<bool> Over; public bool Heard, Twice; }
    readonly Dictionary<int, Asked> waiting = new();
    /// <summary>It couldn't speak, or ended by itself: its files may be damaged.</summary>
    public Action Failing;
    Process helper; int next, failed; long failedAt;
    bool starting; int launch;   // launch: which start is the wanted one, when it was closed meanwhile
    /// <summary>For tests, whose own program isn't Isola.</summary>
    internal string Exe = Environment.ProcessPath;

    public VoiceClient(string dir) { this.dir = dir; Launch = Open; }

    public bool Running => helper is { HasExited: false };

    public int Make(string language, string voice, string text, Action<short[]> piece, Action<bool> over)
    {
        int id = ++next;
        string line = $"{id}\t{language}\t{voice}\t{(text ?? "").Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ')}";
        waiting[id] = new Asked { Line = line, Piece = piece, Over = over };
        if (!Send(line) && !Start()) { waiting.Remove(id); Ui.Post(() => over?.Invoke(false)); }
        return id;
    }

    public void Cancel(int id) { if (waiting.Remove(id)) Send(id.ToString()); }

    bool Send(string line)
    {
        if (!Running) return false;
        try { helper.StandardInput.WriteLine(line); helper.StandardInput.Flush(); return true; }
        catch { return false; }
    }

    /// <summary>
    /// Has it started, and what's waiting sent once it is. Not on the island's thread: Windows (and an antivirus) takes 50 to 200 ms
    /// to start a program, just as the notification comes up. False when it isn't tried.
    /// </summary>
    bool Start()
    {
        if (starting) return true;
        // it ended by itself three times in a row: something here doesn't agree with it, and a try on every notification won't change that
        if (failed >= 3 && Environment.TickCount64 - failedAt < 10 * 60_000) return false;
        starting = true;
        int mine = ++launch;
        Task.Run(() =>
        {
            Process p = null; string why = null;
            try { p = Launch(); } catch (Exception ex) { why = ex.Message; }
            Ui.Post(() => Started(mine, p, why));
        });
        return true;
    }

    /// <summary>Starting the program, on another thread. Tests put a slow one here.</summary>
    internal Func<Process> Launch;

    Process Open()
    {
        var info = new ProcessStartInfo(Exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, StandardInputEncoding = new UTF8Encoding(false) };
        info.ArgumentList.Add(VoiceHost.Verb); info.ArgumentList.Add(dir);
        var p = Process.Start(info);
        ChildJob.Add(p);
        try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }   // what's being done on the PC comes first
        return p;
    }

    void Started(int mine, Process p, string why)
    {
        if (mine != launch) { End(p); return; }   // closed while it started
        starting = false;
        if (p == null)
        {
            Log.W("voice", "the voice's helper didn't start: " + why); failed++; failedAt = Environment.TickCount64;
            foreach (var id in waiting.Keys.ToList()) Over(id, false);
            return;
        }
        helper = p;
        new Thread(() => Listen(p)) { IsBackground = true, Name = "voice" }.Start();
        Log.D("voice", "the voice's helper started");
        foreach (var (id, w) in waiting.OrderBy(w => w.Key).ToList()) if (waiting.ContainsKey(id) && !Send(w.Line)) Over(id, false);
    }

    static void End(Process p, int wait = 0) { try { if (p is { HasExited: false }) { p.Kill(); if (wait > 0) p.WaitForExit(wait); } } catch { } }

    void Listen(Process p)
    {
        try
        {
            using var r = new BinaryReader(p.StandardOutput.BaseStream);
            while (true)
            {
                int id = r.ReadInt32(), n = r.ReadInt32();
                if (n < 0)
                {
                    string why = Encoding.UTF8.GetString(r.ReadBytes(-n));
                    Ui.Post(() => { Log.W("voice", "couldn't speak: " + why); Over(id, false); Failing?.Invoke(); });
                }
                else if (n == 0) Ui.Post(() => { failed = 0; Over(id, true); });
                else
                {
                    var pcm = new short[n];
                    var bytes = r.ReadBytes(n * 2);
                    if (bytes.Length < n * 2) break;
                    Buffer.BlockCopy(bytes, 0, pcm, 0, bytes.Length);
                    Ui.Post(() => { if (waiting.TryGetValue(id, out var w)) { w.Heard = true; w.Piece?.Invoke(pcm); } });
                }
            }
        }
        catch (EndOfStreamException) { }
        catch (Exception ex) { Log.D("voice", ex.Message); }
        int code = 0;
        try { p.WaitForExit(2000); code = p.ExitCode; } catch { }
        Ui.Post(() =>
        {
            p.Dispose();
            // closed by Isola itself (and by now there may be a new one): nothing went wrong
            if (helper != p) { Log.D("voice", "the voice's helper was closed"); return; }
            helper = null;
            if (code != 0) { failed++; failedAt = Environment.TickCount64; Log.W("voice", $"the voice's helper ended with {code:x}"); }
            else Log.D("voice", "the voice's helper closed");
            // it closes by itself after a while with nothing to say, and what was asked for in that very moment went
            // nowhere: asked once more. What was half said is over
            foreach (var (id, w) in waiting.ToList())
                if (!waiting.ContainsKey(id)) continue; else if (w.Heard || w.Twice || !(Running ? Send(w.Line) : Start())) Over(id, false); else w.Twice = true;
            if (code != 0) Failing?.Invoke();
        });
    }

    void Over(int id, bool well) { if (waiting.Remove(id, out var w)) w.Over?.Invoke(well); }

    /// <summary>It runs and answers nothing: ended, so the next thing to say starts a new one.</summary>
    public void Stuck()
    {
        if (!Running) return;
        Log.W("voice", "the voice's helper doesn't answer; ended");
        failed++; failedAt = Environment.TickCount64;
        Close(wait: false);
    }

    /// <summary>Closed now, its files let go (they're about to be removed), or Isola is quitting.</summary>
    public void Close(bool wait = true)
    {
        var p = helper; helper = null; launch++; starting = false;
        End(p, wait ? 2000 : 0);
        foreach (var id in waiting.Keys.ToList()) Over(id, false);
    }
}
