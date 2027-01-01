using Isola.App;
using Isola.Native;
using Isola.Render;

namespace Isola.Arrange;

/// <summary>How windows are arranged, from Settings.</summary>
/// <param name="Reach">how near an edge has to be to pull, in pixels at 100%; 0: nothing pulls</param>
/// <param name="FreeKey">held, nothing pulls and nothing is offered</param>
/// <param name="Slide">let go of in motion, a window slides on</param>
public sealed record DragSettings(int Reach, int FreeKey, bool Slide, bool Animated, int Gap)
{
    /// <summary>Held as the drag begins, the windows standing beside it come along.</summary>
    public const int TogetherKey = 0x10;
}

/// <summary>What a drag needs to know as it begins.</summary>
/// <param name="Hwnd">the window</param>
/// <param name="Cursor">where the pointer was as Windows said so: for a quick hand, well past where the button went down</param>
/// <param name="Frame">where the window was then</param>
/// <param name="Before">the size it had before it was arranged: it gets it back as it's taken away; null when it wasn't</param>
/// <param name="Scale">of the screen it's on</param>
/// <param name="With">the others in its group, and where they are</param>
/// <param name="Grab">where on it the pointer holds it, when it's known better than from where the two are; its program isn't dragging it then</param>
/// <param name="Large">it was maximized; by the time anybody looks Windows may have given it its size back</param>
/// <param name="Magnet">the edges of everything else; without the group when that comes along</param>
/// <param name="Panes">the screens and their scales</param>
/// <param name="Theirs">its program goes on moving it (a browser's tab, which may go back into another window): it's only watched until it's let go</param>
/// <param name="Unsure">what it's held by couldn't be told yet, and is asked once it's under the hand again</param>
public sealed record DragStart(nint Hwnd, POINT Cursor, RECT Frame, RECT? Before, float Scale, IReadOnlyDictionary<nint, RECT> With, Magnet Magnet, Magnet MagnetTogether, IReadOnlyList<RECT> Works, (double x, int y)? Grab = null, bool Large = false, IReadOnlyList<Pane> Panes = null, bool Theirs = false, bool Unsure = false);

/// <summary>A drag as it is now, for whoever draws it. Never changed once it's handed out.</summary>
/// <param name="Speed">of the window, in pixels a second at 100%</param>
/// <param name="Free">the key that holds everything off is down</param>
/// <param name="Off">it has come off the place it had; until then it's back there if it's let go</param>
public sealed record DragNow(DragStart Start, POINT Cursor, RECT Frame, double Speed, Pull Pull, bool Free, bool Together, bool Off);

/// <summary>The windows themselves, as a drag moves them.</summary>
public interface IMovable
{
    /// <summary>What's seen of a window, without the borders nobody sees; null when it's gone or put away.</summary>
    RECT? Frame(nint h);
    /// <summary>Asks a window to be there; it's not waited for.</summary>
    void Put(nint h, RECT frame, bool sized);
    /// <summary>Ends the window's own drag: from here on it's moved from outside.</summary>
    void Take(nint h);
    bool Maximized(nint h);
    /// <summary>Whether that spot of it is its title bar; null when it doesn't answer.</summary>
    bool? Titled(nint h, POINT p);
    bool Held(int vk);
}

/// <summary>
/// One drag, from the moment a window begins to follow the pointer until it lies still.
///
/// A program moves its window itself while its title bar is held, wherever the pointer goes, so a window can't be made to
/// stick from outside: at the next move of the mouse it's back under the pointer. So once it has begun, that drag is
/// ended (its program is told the button was let go; the button really is still down, and nothing is sent to the
/// keyboard or the mouse), and the window is moved from here for the rest of the way. Tried with every kind of window
/// there is: they let go within 15 ms and none takes itself back.
///
/// All on the drag's own thread, but for <see cref="Now"/>.
/// </summary>
public sealed class DragRun
{
    readonly IMovable windows;
    public DragSettings Set;
    public DragRun(IMovable windows, DragSettings set) { this.windows = windows; Set = set; }

    /// <summary>The drag going on, or null. Any thread may read it.</summary>
    public DragNow Now => now;
    volatile DragNow now;
    /// <summary>Something else is meant with it than sticking (a side of the screen, a layout): nothing pulls meanwhile, and it doesn't slide. Set from the UI thread.</summary>
    public volatile bool Aimed;

    /// <summary>The window has been taken over. All of these on the drag's thread.</summary>
    public Action<DragNow> Taken = _ => { };
    /// <summary>It isn't a drag at all: the window is being sized.</summary>
    public Action<DragStart> Sized = _ => { };
    /// <summary>The button was let go; with whether it's sliding on.</summary>
    public Action<DragNow, bool> Dropped = (_, _) => { };
    /// <summary>It lies still, and what it stuck to.</summary>
    public Action<nint, RECT, Pull> Rested = (_, _, _) => { };
    /// <summary>It was given up, or its window is gone.</summary>
    public Action<nint> Over = _ => { };
    /// <summary>A slide is over: how fast it began, how far it went and what ended it, for the log.</summary>
    public Action<string> Slid = _ => { };
    /// <summary>A window sent somewhere (<see cref="Glide"/>) is there, or as near as it goes.</summary>
    public Action<nint, RECT> Arrived = (_, _) => { };

    // ---- while the button is down ------------------------------------------------------------------------------

    DragStart start; POINT cursor; bool taken, together, loose, pending;
    double grabX, grabY;            // where in the window the pointer holds it, as a share of its width, and in pixels
    (int w, int h) size; double sent; RECT asked; readonly Throw path = new(), hand = new();
    bool large;                     // it was maximized as it began
    (POINT at, bool known) looked; bool answered; double askedAt;   // where the window was at the last look; its program answered since the pointer stopped; when it was last asked
    (int x, int y)? grip; int asks; double moved;   // where on the window the pointer has it, seen as it follows; how often it was asked about; the pointer's last move
    RECT place;                     // where the window is wanted now
    (int w, int h) own; float ownScale;   // the size it was given last, and the scale that was for
    Pull pull; readonly Crossing crossing = new();
    /// <summary>How many times the held window went to a screen with another scale, for the log.</summary>
    public int Crossed => crossing.Times;

    /// <summary>How far an arranged window has to be pulled before it comes off, in pixels at 100%: a click that slips doesn't undo a layout.</summary>
    internal const int Sticks = 16;
    /// <summary>A window's own buttons, at the right of its title bar, in pixels at 100%: given its size back, it isn't held by one of them.</summary>
    const int Buttons = 150;

    public bool Dragging => start != null;
    /// <summary>The window that's held while its own program moves it; 0: none is.</summary>
    public nint Theirs => start is { Theirs: true } s ? s.Hwnd : 0;
    public bool Busy => start != null || glides.Count > 0 || slide != null || check != null;

    /// <param name="came">how the hand came from where the button went down: a quick flick is half over as the drag begins</param>
    public void Begin(DragStart s, Throw came = null)
    {
        Stop(s.Hwnd);
        start = s; large = s.Large || s.Hwnd != 0 && windows.Maximized(s.Hwnd); cursor = s.Cursor; taken = false; loose = false; pending = false; pull = default; Aimed = false;
        path.Clear(); hand.Clear(); if (came != null) hand.From(came); now = null; grip = null; asks = 0; moved = double.PositiveInfinity; looked = default; answered = false; askedAt = double.NegativeInfinity;
    }

    /// <summary>The other windows aren't the ones there were, or lie differently.</summary>
    public void Renew(Magnet magnet, Magnet together, IReadOnlyList<RECT> works)
    {
        if (start == null) return;
        start = start with { Magnet = magnet, MagnetTogether = together, Works = works }; pending = true;
    }

    public void Move(POINT p, double t)
    {
        if (start == null) return;
        var was = cursor; cursor = p; pending = true; moved = t; answered = false;
        if (!taken && Grasp(was, fresh: true) && !start.Unsure) TryTake(t);   // (a window isn't asked anything from here: the mouse waits)
        hand.Add(t, p.X, p.Y);
    }

    /// <summary>
    /// Windows says that a drag begins some 30 ms after the hand moved off, and by then a quick one is far from where it
    /// took hold. But Windows moves the window by that spot, so once it has moved, the two tell it: a move of the pointer
    /// is told before the window follows it, so it's where it was before this one. Only if the window came along with
    /// that one: a busy program's hangs behind, and is held somewhere else by the look of it.
    /// </summary>
    bool Grasp(POINT was, bool fresh = false)
    {
        if (start.Grab != null) return true;
        if (windows.Frame(start.Hwnd) is not { } f || f.Left == start.Frame.Left && f.Top == start.Frame.Top) return false;
        var before = looked; looked = (new(f.Left, f.Top), true);
        bool sized = !large && (f.Width != start.Frame.Width || f.Height != start.Frame.Height);   // (that's no drag, and needs no spot)
        if (fresh && !sized && (!before.known || before.at.X == f.Left && before.at.Y == f.Top)) return false;
        grip = (Math.Clamp(was.X - f.Left, 0, Math.Max(0, f.Width - 1)), Math.Clamp(was.Y - f.Top, 0, Math.Max(0, f.Height - 1)));
        return true;
    }

    /// <summary>What Windows moves so far, from the drag's own loop: what it's held by is asked here, and a pointer that stopped again gives no more moves.</summary>
    void Settle(double t, bool last = false)
    {
        bool still = last || t - moved > 0.03;
        if (still && !Grasp(cursor)) return;
        if (start.Unsure || still && !answered && !last && start.Grab == null)
        {
            if (grip is not { } g || windows.Frame(start.Hwnd) is not { } f) return;
            if (!start.Unsure && t - askedAt < 0.1 && !last) return;   // the mouse waits for the answer too
            // the mouse goes on while its program is waited for: by the answer the window may be taken over, or no drag at all
            var of = start; askedAt = t; bool? title = windows.Titled(of.Hwnd, new(f.Left + g.x, f.Top + g.y));
            if (start != of || taken) return;
            // it went on while it was asked: that was another spot of it
            if (title == false && !last && windows.Frame(start.Hwnd) is { } then && (then.Left != f.Left || then.Top != f.Top)) return;
            if (title == null && !last && (!start.Unsure || ++asks < 3)) return;
            if (start.Unsure) start = start with { Theirs = title != true, Unsure = false };
            // a program that has just answered gets to where the pointer is next, and shows then what it's held by
            answered = still; if (!last) return;
            Grasp(cursor);
        }
        if (still || start.Grab != null) TryTake(t);
    }

    void TryTake(double t)
    {
        // Windows gives a maximized window its size back first, once it's pulled far enough
        if (windows.Maximized(start.Hwnd) || windows.Frame(start.Hwnd) is not { } f) return;
        if (start.Grab == null && f.Left == start.Frame.Left && f.Top == start.Frame.Top) return;
        bool kept = f.Width == start.Frame.Width && f.Height == start.Frame.Height;
        if (!kept && !large && !start.Theirs) { var s = start; start = null; now = null; Sized(s); return; }
        taken = true;
        together = start.With.Count > 0 && windows.Held(DragSettings.TogetherKey);
        if (start.Theirs) together = false; else if (start.Grab == null) windows.Take(start.Hwnd);
        // (one that came out of being maximized is where Windows put it under the pointer)
        if (start.Grab is { } g) (grabX, grabY) = g;
        else { var (x, y) = grip ?? (cursor.X - f.Left, cursor.Y - f.Top); grabX = f.Width > 0 ? Math.Clamp((double)x / f.Width, 0, 1) : 0.5; grabY = y; }
        size = (f.Width, f.Height); place = asked = f; sent = double.NegativeInfinity;
        loose = !kept || start.With.Count == 0 && start.Before == null || together || start.Theirs;
        crossing.Begin(start.Panes, f); own = (f.Width, f.Height); ownScale = crossing.ScaleAt(f);
        Publish(t);
        Taken(now);
    }

    void Publish(double t)
    {
        path.Add(t, place.Left, place.Top);
        var (vx, vy) = path.Speed(t);
        now = new DragNow(start, cursor, place, Math.Sqrt(vx * vx + vy * vy) / start.Scale, pull, windows.Held(Set.FreeKey), together, loose);
    }

    Magnet Edges => together ? start.MagnetTogether : start.Magnet;
    int Reach(DragStart s) => (int)MathF.Round(Set.Reach * s.Scale);

    /// <summary>The window, and with it the others that come along: what sticks is all of it.</summary>
    RECT Outer(RECT w)
    {
        if (!together) return w;
        int dx = w.Left - start.Frame.Left, dy = w.Top - start.Frame.Top;
        foreach (var r in start.With.Values) w = Union(w, Magnet.Moved(r, dx, dy));
        return w;
    }
    internal static RECT Union(RECT a, RECT b) => new(Math.Min(a.Left, b.Left), Math.Min(a.Top, b.Top), Math.Max(a.Right, b.Right), Math.Max(a.Bottom, b.Bottom));

    /// <summary>How long a window may take over a move before it's asked for the next one all the same.</summary>
    const double Patience = 0.04;

    void Follow(double t)
    {
        if (!taken) { if (windows.Frame(start.Hwnd) == null) Cancel(); else Settle(t); return; }
        if (windows.Frame(start.Hwnd) is not { } f) { Cancel(); return; }
        if (start.Theirs)
        {
            bool still = !pending && f.Left == place.Left && f.Top == place.Top && f.Width == size.w && f.Height == size.h;
            pending = false; place = asked = f; size = (f.Width, f.Height);
            if (!still || path.Speed(t) is var v && v.x == 0 && v.y == 0 && now.Speed > 0) Publish(t);
            return;
        }
        // one that hasn't come to where it was last asked to be is still busy with that: more would only pile up
        if (!Near(f, asked) && t - sent < Patience) return;
        bool resized = f.Width != size.w || f.Height != size.h;
        if (!pending && !resized && pull == default) { if (now != null && path.Speed(t) is var s && s.x == 0 && s.y == 0 && now.Speed > 0) Publish(t); return; }
        pending = false;
        if (!loose)
        {
            if (Math.Max(Math.Abs(cursor.X - start.Cursor.X), Math.Abs(cursor.Y - start.Cursor.Y)) < Sticks * start.Scale)
            {
                place = start.Frame; Ask(place, t); Publish(t); return;
            }
            loose = true;
            if (start.Before is { } b)
            {
                // its own size again, held at the same part of its title bar
                f = new RECT(f.Left, f.Top, f.Left + b.Width, f.Top + b.Height);
                double most = Math.Max(0, b.Width - Buttons * start.Scale);
                grabX = Math.Min(grabX * b.Width, most) / Math.Max(1, b.Width);
                size = (f.Width, f.Height); own = size; ownScale = crossing.ScaleAt(start.Frame); place = crossing.Stay(At(f)); windows.Put(start.Hwnd, place, true); asked = place; sent = t; pending = true;
                Publish(t); return;
            }
        }
        // a program that sizes itself for the screen it came to is held at the same part of its title bar, as long as that leaves it there
        if (resized) { if (!crossing.Holds(At(f))) grabX = Crossing.Grab(grabX, size.w, f.Width); asked = f; grabY *= size.h > 0 && Math.Abs((double)f.Width / size.w - (double)f.Height / size.h) < 0.05 ? (double)f.Height / size.h : 1; size = (f.Width, f.Height); }
        var to = At(f);
        bool free = windows.Held(Set.FreeKey);
        pull = free || Aimed ? default : Edges.Snap(Outer(to), Reach(start), over: true);
        place = Magnet.Moved(to, pull.Dx, pull.Dy);
        if (crossing.Keep(place, cursor) is var over && !Same(over, place)) { place = over; pull = default; }
        Ask(place, t);
        Publish(t);
    }

    RECT At(RECT f)
    {
        int x = (int)Math.Round(cursor.X - grabX * f.Width), y = (int)Math.Round(cursor.Y - grabY);
        return new RECT(x, y, x + f.Width, y + f.Height);
    }

    void Ask(RECT to, double t)
    {
        if (to.Left == asked.Left && to.Top == asked.Top) return;
        windows.Put(start.Hwnd, to, false);
        if (together) foreach (var (h, r) in start.With) windows.Put(h, Magnet.Moved(r, to.Left - start.Frame.Left, to.Top - start.Frame.Top), false);
        asked = to; sent = t;
    }

    /// <summary>The button came up. Before the window was taken over, it was no more than a click.</summary>
    public void Release(POINT p, double t)
    {
        if (start == null) return;
        if (!taken) { cursor = p; Settle(t, last: true); if (start == null) return; }   // a flick may be over before it was looked at
        if (!taken) { start = null; now = null; return; }
        if (p.X != cursor.X || p.Y != cursor.Y) { cursor = p; pending = true; }
        sent = double.NegativeInfinity;
        Follow(t);
        if (start == null) return;
        if (crossing.Times > 0 && ownScale > 0) { var sizes = new Crossing(); sizes.Begin(start.Panes, place); check = (start.Hwnd, own, ownScale, sizes, t + 0.25); }
        Publish(t);
        var s = start; var last = now;
        start = null; now = null;
        var (vx, vy) = hand.Thrown(t, s.Scale);
        // where it's stuck, it stays, unless it's thrown hard enough to come off
        if (pull.X && Throw.Caught(vx, Reach(s))) vx = 0; if (pull.Y && Throw.Caught(vy, Reach(s))) vy = 0;
        bool slides = Set.Slide && Set.Animated && !Aimed && !last.Free && loose && Math.Sqrt(vx * vx + vy * vy) >= Throw.Least * s.Scale;
        // its program moved it, so nothing pulled at it on the way: it goes up to an edge it was let go beside
        if (s.Theirs && !slides && !Aimed && !last.Free && s.Magnet.Snap(place, Reach(s), over: true) is { } p0 && (p0.X || p0.Y))
        {
            pull = p0; place = Magnet.Moved(place, p0.Dx, p0.Dy); windows.Put(s.Hwnd, place, false); last = last with { Frame = place, Pull = pull };
        }
        if (slides) { slide = new Sliding(s, last, place.Left, place.Top, vx, vy, cursor.X - place.Left, cursor.Y - place.Top, t); slide.Crossing.Begin(s.Panes, place); }
        Dropped(last, slides);
        if (!slides) Rested(s.Hwnd, place, pull);
    }

    /// <summary>Esc: back to where it was, in the size it had there.</summary>
    public void GiveUp(double t)
    {
        if (start == null) return;
        var s = start; bool was = taken && !s.Theirs;   // (its program puts that one back itself)
        Cancel();
        if (was) { Glide(s.Hwnd, s.Frame, t); if (together) foreach (var (h, r) in s.With) Glide(h, r, t); }
    }

    void Cancel() { nint h = start.Hwnd; start = null; now = null; pull = default; if (taken) Over(h); }

    // ---- after it --------------------------------------------------------------------------------------------------

    sealed class Sliding(DragStart start, DragNow last, double x, double y, double vx, double vy, double holdX, double holdY, double t)
    {
        public readonly DragStart Start = start; public readonly DragNow Last = last;
        public double X = x, Y = y, Vx = vx, Vy = vy, At = t; public readonly double HoldX = holdX, HoldY = holdY; public Pull Pull = last.Pull; public RECT Asked = last.Frame; public double Sent = t;
        public readonly double First = Math.Sqrt(vx * vx + vy * vy), X0 = x, Y0 = y, Began = t; public (int w, int h) Size = (last.Frame.Width, last.Frame.Height); public readonly Crossing Crossing = new();
    }
    Sliding slide;

    void Slide(double t)
    {
        var s = slide;
        void End(string why, RECT lies, Pull p) { slide = null; Slid($"{s.First:0} px/s, {Math.Sqrt((lies.Left - s.X0) * (lies.Left - s.X0) + (lies.Top - s.Y0) * (lies.Top - s.Y0)):0} px in {(t - s.Began) * 1000:0} ms: {why}"); Rested(s.Start.Hwnd, lies, p); }
        if (windows.Frame(s.Start.Hwnd) is not { } f) { slide = null; Slid("its window is gone"); Over(s.Start.Hwnd); return; }
        bool there = Near(f, s.Asked);
        // it sized itself for the screen it came to: its middle stays where it is
        if (f.Width != s.Size.w || f.Height != s.Size.h) { s.X += (s.Size.w - f.Width) / 2.0; s.Size = (f.Width, f.Height); s.Asked = f; there = true; }
        // somewhere else than it was put, for longer than a busy program takes: that program has it
        if (!there && t - s.Sent > 0.3) { End("moved by its program", f, default); return; }
        double dt = Math.Clamp(t - s.At, 0, 0.05); s.At = t;
        var (dx, vx) = Throw.Step(s.Vx, dt); var (dy, vy) = Throw.Step(s.Vy, dt);
        var (hx, hy, wallX, wallY) = Throw.Within(s.X + dx + s.HoldX, s.Y + dy + s.HoldY, s.X + s.HoldX, s.Y + s.HoldY, s.Start.Works);
        s.X = hx - s.HoldX; s.Y = hy - s.HoldY; s.Vx = wallX ? vx * -0.05 : vx; s.Vy = wallY ? vy * -0.05 : vy;
        int x = (int)Math.Round(s.X), y = (int)Math.Round(s.Y);
        var to = new RECT(x, y, x + f.Width, y + f.Height);
        var edges = s.Last.Together ? s.Start.MagnetTogether : s.Start.Magnet;
        int dxAll = to.Left - s.Start.Frame.Left, dyAll = to.Top - s.Start.Frame.Top;
        var outer = to; if (s.Last.Together) foreach (var r in s.Start.With.Values) outer = Union(outer, Magnet.Moved(r, dxAll, dyAll));
        int reach = Reach(s.Start); var p = edges.Snap(outer, reach);
        if (!Throw.Caught(s.Vx, reach)) p = p with { X = false, Dx = 0, OfX = 0 };
        if (!Throw.Caught(s.Vy, reach)) p = p with { Y = false, Dy = 0, OfY = 0 };
        // caught on the way: that axis is where it ends
        if (p.X) { to = Magnet.Moved(to, p.Dx, 0); s.X = to.Left; s.Vx = 0; }
        if (p.Y) { to = Magnet.Moved(to, 0, p.Dy); s.Y = to.Top; s.Vy = 0; }
        s.Pull = p;
        if (s.Crossing.Keep(to, new((to.Left + to.Right) / 2, (to.Top + to.Bottom) / 2)) is var over && !Same(over, to)) { to = over; s.X = to.Left; s.Y = to.Top; }
        if (to.Left != s.Asked.Left || to.Top != s.Asked.Top)
        {
            windows.Put(s.Start.Hwnd, to, false);
            if (s.Last.Together) foreach (var (h, r) in s.Start.With) windows.Put(h, Magnet.Moved(r, to.Left - s.Start.Frame.Left, to.Top - s.Start.Frame.Top), false);
            s.Asked = to; s.Sent = t;
        }
        if (Math.Sqrt(s.Vx * s.Vx + s.Vy * s.Vy) > 14 * s.Start.Scale) return;
        End(p.X || p.Y ? "caught by an edge" : "came to rest", to, p);
    }

    sealed class Gliding { public nint Hwnd; public RECT From, To, Asked; public double Began, Sent; public double Vx, Vy; public RECT? Within; public int Fixes; public bool Sized; }
    readonly List<Gliding> glides = new();
    /// <summary>How long a window takes to its place: long enough to be followed, over before it's waited for.</summary>
    internal const double Way = 0.26;

    public bool IsGliding(nint h) => glides.Any(g => g.Hwnd == h);
    /// <summary>Where it's on its way to; null when it's on none.</summary>
    public RECT? Bound(nint h) => glides.FirstOrDefault(g => g.Hwnd == h)?.To;

    /// <summary>Sends a window somewhere, in that size.</summary>
    /// <param name="within">the screen it has to stay on, for one that won't get as small as its place</param>
    public void Glide(nint h, RECT to, double t, RECT? within = null)
    {
        double vx = 0, vy = 0;
        if (slide?.Start.Hwnd == h) (vx, vy) = (slide.Vx, slide.Vy);
        Stop(h);
        if (windows.Frame(h) is not { } f) return;
        glides.Add(new Gliding { Hwnd = h, From = f, To = to, Asked = f, Began = Set.Animated ? t : t - Way, Sent = double.NegativeInfinity, Vx = vx, Vy = vy, Within = within, Sized = f.Width != to.Width || f.Height != to.Height });
    }

    /// <summary>It's somebody else's now.</summary>
    public void Stop(nint h)
    {
        glides.RemoveAll(g => g.Hwnd == h); if (check?.h == h) check = null;
        if (slide?.Start.Hwnd == h) { slide = null; Slid("taken hold of again"); Over(h); }
    }

    /// <summary>Fast away, slow to rest.</summary>
    internal static double Along(double p) { p = Math.Clamp(p, 0, 1); double q = 1 - p; return 1 - q * q * q * q; }

    void Glides(double t)
    {
        for (int i = glides.Count - 1; i >= 0; i--)
        {
            var g = glides[i];
            if (windows.Frame(g.Hwnd) is not { } f) { glides.RemoveAt(i); continue; }
            double p = (t - g.Began) / Way;
            bool there = Near(f, g.Asked) && (!g.Sized || Math.Abs(f.Width - g.Asked.Width) <= 2 && Math.Abs(f.Height - g.Asked.Height) <= 2);
            if (p < 1)
            {
                if (!there && t - g.Sent < Patience) continue;   // a heavy window draws fewer steps, and isn't sent ones it can't keep up with
                double e = Along(p);
                // what's left of a throw carries it off its line a little, and is gone well before it arrives
                double ox = g.Vx * Throw.Fade * p * (1 - p) * (1 - p), oy = g.Vy * Throw.Fade * p * (1 - p) * (1 - p);
                int L(int a, int b, double o = 0) => (int)Math.Round(a + (b - a) * e + o);
                var to = new RECT(L(g.From.Left, g.To.Left, ox), L(g.From.Top, g.To.Top, oy), 0, 0);
                to.Right = to.Left + L(g.From.Width, g.To.Width); to.Bottom = to.Top + L(g.From.Height, g.To.Height);
                if (!Same(to, g.Asked)) { windows.Put(g.Hwnd, to, g.Sized); g.Asked = to; g.Sent = t; }
                continue;
            }
            if (!Same(g.Asked, g.To)) { windows.Put(g.Hwnd, g.To, true); g.Asked = g.To; g.Sent = t; g.Sized = true; continue; }
            if (Same(f, g.To, 2)) { glides.RemoveAt(i); Arrived(g.Hwnd, f); continue; }
            if (t - g.Sent < 0.12) continue;
            // it's not where it was sent: it may have sized itself for another screen's scale, or doesn't get that small
            if (g.Fixes++ < 2) { windows.Put(g.Hwnd, g.To, true); g.Sent = t; continue; }
            glides.RemoveAt(i);
            if (g.Within is { } w && (f.Right > w.Right && f.Left > w.Left || f.Bottom > w.Bottom && f.Top > w.Top))
            {
                f = Magnet.Moved(f, Math.Max(w.Left - f.Left, Math.Min(0, w.Right - f.Right)), Math.Max(w.Top - f.Top, Math.Min(0, w.Bottom - f.Bottom)));
                windows.Put(g.Hwnd, f, false);
            }
            Arrived(g.Hwnd, f);
        }
    }
    /// <summary>It's where it was asked to be. A program with a measure of its own counts in steps of up to two pixels here.</summary>
    static bool Near(RECT a, RECT b) => Math.Abs(a.Left - b.Left) <= 2 && Math.Abs(a.Top - b.Top) <= 2;
    static bool Same(RECT a, RECT b, int by = 0) => Math.Abs(a.Left - b.Left) <= by && Math.Abs(a.Top - b.Top) <= by && Math.Abs(a.Right - b.Right) <= by && Math.Abs(a.Bottom - b.Bottom) <= by;

    (nint h, (int w, int h) own, float scale, Crossing screens, double at)? check;
    /// <summary>It lies still, and its program has had the time to size itself.</summary>
    void Check(double t)
    {
        var c = check.Value; if (t < c.at || slide?.Start.Hwnd == c.h) return;
        check = null;
        if (windows.Maximized(c.h) || windows.Frame(c.h) is not { } f || c.screens.Right(f, c.own, c.scale) is not { } to) return;
        windows.Put(c.h, new RECT(f.Left, f.Top, f.Left + to.w, f.Top + to.h), true);
        Slid($"{f.Width}x{f.Height} is its size for another screen: {to.w}x{to.h}");
    }

    /// <summary>Everything that's due now.</summary>
    public void Step(double t)
    {
        if (start != null) Follow(t);
        if (slide != null) Slide(t);
        if (glides.Count > 0) Glides(t);
        if (check != null) Check(t);
    }
}
