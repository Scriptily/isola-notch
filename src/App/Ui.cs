using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Isola.Native;

namespace Isola.App;

/// <summary>Time source. Real code reads Stopwatch; tests drive a fake one.</summary>
public interface IClock
{
    /// <summary>Monotonic seconds.</summary>
    double Now { get; }
    DateTime Wall { get; }
}

public sealed class RealClock : IClock
{
    static readonly double freq = Stopwatch.Frequency;
    public double Now => Stopwatch.GetTimestamp() / freq;
    public DateTime Wall => WallNow;
    /// <summary>The time of day, for what has no clock of its own: the real one, but for the README's pictures.</summary>
    public static DateTime WallNow => DateTime.Now + shift;
    // the README's pictures: a made-up time of day that runs on from there (ISOLA_SHOWCASE_TIME, as 2026-06-09T09:41),
    // so a recording doesn't show when, or in which time zone, it was made
    static readonly TimeSpan shift = DateTime.TryParse(Environment.GetEnvironmentVariable("ISOLA_SHOWCASE_TIME"),
        System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var at) ? at - DateTime.Now : TimeSpan.Zero;
}

/// <summary>
/// The UI thread's dispatcher and one-shot timers. Services raise events on
/// whatever thread WinRT or the thread pool hands them; everything that touches
/// island state is marshalled here with <see cref="Post"/>, so the island
/// itself is single-threaded and needs no locks.
/// </summary>
public static class Ui
{
    static readonly ConcurrentQueue<(Action act, string from, int line)> queue = new();
    static nint wakeHwnd;
    public const uint WM_WAKE = Win32.WM_APP + 1;
    public static int ThreadId { get; private set; }
    public static IClock Clock { get; set; } = new RealClock();

    sealed class Timer { public double Due; public Action Act; public long Id; public bool Dead; public string From; public int Line; }
    static readonly List<Timer> timers = new();
    static long nextId = 1;

    public static void Init(nint hwnd) { wakeHwnd = hwnd; ThreadId = Environment.CurrentManagedThreadId; }
    public static bool OnUiThread => Environment.CurrentManagedThreadId == ThreadId;

    public static void Post(Action a, [CallerMemberName] string from = null, [CallerLineNumber] int line = 0)
    {
        queue.Enqueue((a, from, line));
        if (wakeHwnd != 0) Win32.PostMessageW(wakeHwnd, WM_WAKE, 0, 0);
    }

    /// <summary>Run now if already on the UI thread, else post.</summary>
    public static void Run(Action a, [CallerMemberName] string from = null, [CallerLineNumber] int line = 0) { if (OnUiThread) a(); else Post(a, from, line); }

    public static void Drain()
    {
        int n = 0;
        while (n++ < 512 && queue.TryDequeue(out var a)) Timed("posted", a.act, a.from, a.line);
    }

    /// <summary>One-shot timer on the UI thread. Returns an id for <see cref="Cancel"/>.</summary>
    public static long After(double seconds, Action a, [CallerMemberName] string from = null, [CallerLineNumber] int line = 0)
    {
        var t = new Timer { Due = Clock.Now + Math.Max(0, seconds), Act = a, Id = nextId++, From = from, Line = line };
        timers.Add(t);
        return t.Id;
    }

    public static void Cancel(ref long id)
    {
        long i = id;
        if (i != 0) foreach (var t in timers) if (t.Id == i) t.Dead = true;
        id = 0;
    }

    /// <summary>Seconds until the next live timer is due, or +inf.</summary>
    public static double NextDue()
    {
        double now = Clock.Now, best = double.PositiveInfinity;
        foreach (var t in timers) if (!t.Dead) best = Math.Min(best, t.Due - now);
        return best;
    }

    public static void RunTimers()
    {
        double now = Clock.Now;
        if (timers.Count == 0) return;
        var due = timers.Where(t => !t.Dead && t.Due <= now).OrderBy(t => t.Due).ToList();
        timers.RemoveAll(t => t.Dead || t.Due <= now);
        foreach (var t in due) Timed("timer", t.Act, t.From, t.Line);
    }

    /// <summary>Longer than this on the UI thread and a refresh or two goes by without a frame: the log says what it was.</summary>
    internal const double Slow = 0.012;
    static void Timed(string what, Action a, string from, int line)
    {
        long t0 = Stopwatch.GetTimestamp();
        Guard(what, a);
        Took(Stopwatch.GetElapsedTime(t0).TotalSeconds, () => $"{what} by {from}, line {line}");
    }
    /// <summary>A part of something that has held this thread up, by its name.</summary>
    internal static T Timed<T>(string what, Func<T> f)
    {
        long t0 = Stopwatch.GetTimestamp();
        try { return f(); } finally { Took(Stopwatch.GetElapsedTime(t0).TotalSeconds, () => what); }
    }
    internal static void Took(double seconds, Func<string> what) { if (seconds > Slow) Log.D("perf", FormattableString.Invariant($"the main thread was held up {seconds * 1000:0} ms: {what()}")); }

    /// <summary>
    /// A fault in one feature must never take the island down: log it, carry on.
    /// </summary>
    public static void Guard(string what, Action a)
    {
        try { a(); }
        catch (Exception ex) { Log.E("ui", $"{what} failed", ex); }
    }

    // ---- while Windows runs a loop of its own ---------------------------------------------------------------------
    // A drag out of the shelf, a menu, a folder window or Settings being moved: until they end, Windows takes the messages
    // and the app's own loop doesn't turn. Everything stood still meanwhile, and Win+V and Alt+Tab, whose keys had already
    // been taken, did nothing.

    /// <summary>One turn of the app's loop, without its messages.</summary>
    public static Action Turn = () => { };
    public const nint ModalTimer = 71;
    static int modal; static bool turning;

    public static void EnterModal()
    {
        turning = false;   // (this one may have been opened by something in a turn of the last)
        if (modal++ == 0 && wakeHwnd != 0) Win32.SetTimer(wakeHwnd, (nuint)ModalTimer, 10, 0);
    }
    public static void LeaveModal()
    {
        if (modal == 0) return;
        if (--modal == 0 && wakeHwnd != 0) Win32.KillTimer(wakeHwnd, (nuint)ModalTimer);
    }
    public static T Modal<T>(Func<T> loop) { bool was = turning; EnterModal(); try { return loop(); } finally { LeaveModal(); turning = was; } }

    /// <summary>The timer, or something posted, arrived in such a loop. In the app's own it does nothing: that one turns by itself.</summary>
    public static void InModal()
    {
        if (modal == 0 || turning) return;
        turning = true;
        try { Guard("a turn", Turn); } finally { turning = false; }
    }

    public static void Reset() { modal = 0; turning = false; timers.Clear(); while (queue.TryDequeue(out _)) { } }
}
