using Isola.App;
using Isola.Native;
using Isola.Render;

namespace Isola.Arrange;

/// <summary>
/// Arranging windows, on the UI thread: what a drag would do where it is now (a side of the screen, a layout, the glass
/// to another window), what it does once it's let go, and the glass and the layouts that show it. The window itself is
/// moved on another thread (<see cref="WindowDrag"/>): nothing here ever holds it up.
/// </summary>
public sealed class Arranger : IDisposable
{
    public readonly Arranged Places;
    readonly IDesk desk; readonly Func<Config> cfg; readonly IClock clock;

    /// <summary>The drag as it is this moment.</summary>
    public Func<DragNow> Now = () => null;
    /// <summary>The drag is meant for a place: it sticks to nothing and isn't thrown.</summary>
    public Action<bool> Aimed = _ => { };
    /// <summary>The drag's thread should know of the groups.</summary>
    public Action<IReadOnlyList<Standing>> GroupsChanged = _ => { };
    /// <summary>A sheet for the glass, and the panel with the layouts; null when they can't be had.</summary>
    public Func<IGlass> MakeGlass = () => null; public Func<IPicker> MakePicker = () => null;
    /// <summary>How far down the island reaches on a screen, in DIPs: the layouts go under it.</summary>
    public Func<Screen, float> IslandOn = _ => 0;
    /// <summary>Something of Isola's has the middle of the screen now (its window switcher): the layouts wait.</summary>
    public Func<bool> Covered = () => false;
    /// <summary>Whether one of a group is being sized by hand right now.</summary>
    public Func<bool> Sizing = () => false;
    /// <summary>Puts windows right under one another, the first one staying where it is.</summary>
    public Action<nint, IReadOnlyList<nint>> Follow = (_, _) => { };
    /// <summary>How round the corners of windows are here, in DIPs.</summary>
    public float Round = 8;

    public Arranger(IDesk desk, IDictionary<nint, RECT> before, Func<Config> cfg, IClock clock)
    {
        this.desk = desk; this.cfg = cfg; this.clock = clock;
        Places = new Arranged(desk, before);
        Places.Changed = () => { GroupsChanged(Places.Groups); still = false; Wake(); };
    }

    // ---- a drag --------------------------------------------------------------------------------------------------

    readonly GlassModel model = new(); readonly List<Goo.Drop> drops = new();
    nint held; bool off; DragNow last; float scale = 1;
    Aim aim; PickerShape shape; double dwell; IPicker picker; IGlass sheet;
    Beside? bridge; nint done;               // what letting go joins it to; the window whose rest is seen to already
    readonly HashSet<Standing> adopted = new();
    nint stands; RECT partner; double until;  // let go beside another and on its way there
    List<(nint h, RECT at)> near = new();

    /// <summary>For the log: what letting go would do now.</summary>
    internal string Meant => aim != null ? $"to {aim.Cell}" : bridge is { } b ? $"beside a window, {b.Apart} px away" : off ? "nowhere in particular" : "where it was";
    internal Aim AimForTest => aim; internal GlassModel ModelForTest => model; internal PickerShape ShapeForTest => shape; internal bool PickingForTest => picking;
    bool picking;

    public void Taken(DragNow n)
    {
        EndGlass();
        held = n.Start.Hwnd; off = false; last = n; scale = n.Start.Scale; done = 0; dwell = 0; rests = 0;
        Wake();
    }

    void Off(DragNow n)
    {
        off = true;
        var with = Places.Groups.FirstOrDefault(g => g.At.ContainsKey(held));
        // the glass it had with the others is there from the start, and stretches as it's pulled away
        model.Begin(held, n.Frame, with?.At.Where(a => a.Key != held).Select(a => (a.Key, a.Value)) ?? []);
        Places.Held = held;
    }

    /// <summary>The size it had before it was dragged anywhere.</summary>
    static RECT Was(DragNow n) => n.Start.Before ?? (n.Frame.Width == n.Start.Frame.Width && n.Frame.Height == n.Start.Frame.Height ? n.Start.Frame : n.Frame);

    /// <summary>
    /// The place the hand is on. The layouts slide with the island: with the hand still, what it was on stays chosen,
    /// or letting go at that moment would put the window somewhere nobody asked for.
    /// </summary>
    (int layout, int cell)? Chosen(POINT p)
    {
        if (chosen is { } c && c.top != shape.Top && Math.Abs(p.X - c.at.X) + Math.Abs(p.Y - c.at.Y) < 12 * shape.Screen.Scale) return c.on;
        var on = shape.At(p); chosen = (on, p, shape.Top); return on;
    }
    ((int, int)? on, POINT at, float top)? chosen;
    DragStart downFrom, began;   // the drag that has left where its window's title bar was, when that was up there
    int deep; double lingers;    // how far down the pointer has been since, and for how long it's been up there

    void Look(DragNow n, double dt)
    {
        last = n;
        if (!off) { if (!n.Off) return; Off(n); }
        var c = cfg();
        bool may = !n.Free && !n.Together;
        var s = may ? Places.ScreenAt(n.Cursor.X, n.Cursor.Y) : null;
        // the layouts, once the pointer has been there a moment: not for one that only passes
        if (s != null && c.ArrangeEdges && !Covered())
        {
            float top = IslandOn(s) + 10;
            if (shape == null || shape.Screen != s) { shape = new PickerShape(s, top); picking = false; dwell = 0; chosen = null; }
            // under what the island shows by now: it goes down and up with a notification, or as the island opens
            else if (Math.Abs(shape.Top - top) > 0.25f) shape = new PickerShape(s, top);
            // a title bar that's up there already (a maximized window's) is on its way down: they come once it's brought up
            // again, or stays around there: then it's them that are looked for
            if (began != n.Start) { began = n.Start; deep = n.Start.Cursor.Y; lingers = 0; }
            deep = Math.Max(deep, n.Cursor.Y);
            if (downFrom != n.Start && (n.Cursor.Y < deep - 6 * s.Scale || !shape.Wanted(n.Cursor, false) || !shape.Wanted(n.Start.Cursor, false) || (lingers += dt) > 0.4)) downFrom = n.Start;
            bool there = downFrom == n.Start && shape.Wanted(n.Cursor, picking);
            if (!there) { if (picking) Picks(false); dwell = Math.Max(0, dwell - dt / 2); }   // (shaken about up there, it's in and out all the time)
            else if (!picking && (dwell += dt) > 0.09) Picks(true);
        }
        else { if (picking) Picks(false); dwell = 0; }
        if (!picking) chosen = null;
        var over = picking ? Chosen(n.Cursor) : null;
        var was = aim;
        aim = over is { } o ? Places.For(s, shape.All[o.layout][o.cell], shape.All[o.layout]) : s != null && c.ArrangeEdges ? Edge(n.Cursor, dt) : null;
        if (aim != null && !aim.Cell.All && !desk.Sizes(held)) aim = null;   // it couldn't be made to fit
        if (was != aim) Aimed(aim != null);
        if (picking || picker != null) (picker ??= MakePicker())?.Show(picking ? shape : null, over);
        if (was == null != (aim == null) || was != null && !was.At.Equals(aim.At)) if (aim != null) Zone(aim, n.Frame); else ZoneAway(n.Frame);

        near.Clear(); bridge = null;
        if (n.Together && c.ArrangeGlass && n.Start.With.Count > 0) { Along(n, dt); return; }
        if (!may || !c.ArrangeGlass || aim != null) { model.Step(dt, n.Frame, 0, near, false, Animated); return; }
        var all = n.Start.Magnet; int reach = (int)(GlassModel.Near * scale);
        var beside = all.Near(n.Frame, reach, (int)(40 * scale));
        foreach (var b in beside)
        {
            if (near.Count == 3 || all.Window(b.Of) is not { } r || desk.Maximized(b.Of) || near.Any(x => x.h == b.Of || Over(x.at, r))) continue;
            // one with a window over most of it has no glass of its own to show
            near.Add((b.Of, r));
            if (Places.Groups.FirstOrDefault(g => g.At.ContainsKey(b.Of)) is { } g && n.Speed < GlassModel.Fast && adopted.Add(g)) { model.Adopt(g.At.Select(a => (a.Key, a.Value))); still = false; }
        }
        model.Step(dt, n.Frame, n.Speed, near, false, Animated);
        bridge = beside.FirstOrDefault(b => near.Any(x => x.h == b.Of) && model.Bridges(b.Apart, scale)) is { Of: not 0 } to ? to : null;
    }
    /// <summary>All of them are in the hand, or were thrown together: their glass goes along as it is.</summary>
    void Along(DragNow n, double dt)
    {
        var f = desk.Frame(n.Start.Hwnd) ?? n.Frame; int dx = f.Left - n.Start.Frame.Left, dy = f.Top - n.Start.Frame.Top;
        near.Clear(); foreach (var (h, r) in n.Start.With) near.Add((h, Magnet.Moved(r, dx, dy)));
        model.Step(dt, f, 0, near, true, Animated);
    }
    /// <summary>The side the hand is at. One shared with another screen is the way over, and a side only for a hand that stops there.</summary>
    Aim Edge(POINT p, double dt)
    {
        if (Places.AtEdge(p, held) is { } at) { rests = 0; return at; }
        var way = Places.AtEdge(p, held, rests: true);
        rests = way == null ? 0 : rests + dt;
        return rests > 0.22 ? way : null;
    }
    double rests;
    void Picks(bool on) { picking = on; if (!on) dwell = 0; Log.D("arrange", on ? "the layouts come" : "the layouts go"); }
    static bool Over(RECT a, RECT b) => a.Left < b.Right && a.Right > b.Left && a.Top < b.Bottom && a.Bottom > b.Top;

    public void Dropped(DragNow n, bool slides)
    {
        if (n.Start.Hwnd != held) return;
        if (n.Off && !off) Look(n, 0);
        var to = aim; var b = bridge; nint h = held;
        held = 0; aim = null; bridge = null; picking = false; shape = null; picker?.Show(null, null); Wake();
        if (!off) return;
        if (to != null && !n.Free)
        {
            done = h; Aimed(false); zoneFor = h; until = clock.Now + 0.6;
            Places.Held = 0; Places.Put(h, to.Screen, to.Cell, to.Layout, Was(n), cfg().ArrangeAssist);
            EndGlass(); return;
        }
        if (!slides && !n.Free && b is { } x && Places.Joined(h, n.Frame, x, n.Start.Magnet.Windows) is { } at)
        {
            done = h; stands = h; until = clock.Now + 0.9; partner = n.Start.Magnet.Window(x.Of).Value;
            near = [(x.Of, partner)];
            Places.Join(h, at, x.Of); Places.Held = 0;
            return;
        }
        if (!slides) return;
        // on its way by itself: the glass goes on looking at where it is
        thrown = h;
    }
    nint thrown;

    /// <summary>It lies still.</summary>
    public void Rested(nint h, RECT at, Pull pull)
    {
        if (done == h) { done = 0; return; }
        if (last == null || last.Start.Hwnd != h) return;
        Places.Held = 0; thrown = 0;
        Places.Rested(h, at, pull, last.Together ? last.Start.With : null);
        if (Places.Groups.Any(g => g.At.ContainsKey(h)) && off && cfg().ArrangeGlass) { stands = h; until = clock.Now + 0.6; near = Places.Groups.First(g => g.At.ContainsKey(h)).At.Where(a => a.Key != h).Select(a => (a.Key, a.Value)).ToList(); }
        Wake();
    }

    /// <summary>The drag was given up (Esc), or its window is gone.</summary>
    public void Over(nint h)
    {
        if (thrown == h && held == 0) { Places.Held = 0; EndGlass(); Places.Look(); Wake(); return; }
        if (held != h) return;
        held = 0; aim = null; bridge = null; picking = false; shape = null; picker?.Show(null, null); Aimed(false);
        if (last != null) ZoneAway(last.Frame);
        Places.GivenUp(h); Places.Look(); EndGlass(); Wake();
    }

    public void Arrived(nint h, RECT at) { Places.Arrived(h, at); if (zoneFor == h) { zoneFor = 0; ZoneDone(); } Wake(); }
    public void MovedItself(nint h) { Places.Forget(h); Places.Look(); }
    public void Resized(IReadOnlyDictionary<nint, RECT> at) { Places.Resized(at); still = false; Wake(); }

    void EndGlass() { if (stands != 0 || held != 0 || model.Held != 0) still = false; model.End(); stands = thrown = 0; adopted.Clear(); near.Clear(); }

    /// <summary>The Windows key and an arrow, with the window in front; 0: none that can be arranged.</summary>
    public void Key(ArrangeKey k, nint h)
    {
        if (held != 0) return;
        nint away = clock.Now - putAway < 4 ? Places.Away : 0; Places.Away = 0;
        // Up right after Down: what went away comes back, whatever is in front by now
        if (k == ArrangeKey.Up && away != 0 && desk.Exists(away) && desk.Minimized(away)) { desk.Return(away); return; }
        if (h == 0) return;
        EndGlass(); Places.Look(); Places.Key(k, h); Wake();
        if (Places.Away != 0) putAway = clock.Now;
    }
    double putAway = double.NegativeInfinity;

    /// <summary>Another window came to the front: the ones it stands with come along.</summary>
    public void Came(nint h)
    {
        if (held != 0) return;
        Places.Look();
        if (Places.Groups.FirstOrDefault(g => g.At.ContainsKey(h)) is not { } g) { still = false; Wake(); return; }
        Follow(h, g.At.Keys.Where(o => o != h).ToList());
        still = false; Wake();
    }

    // ---- the place it would get ----------------------------------------------------------------------------------

    static readonly SpringSpec ZoneIn = new(0.26, 0.92), ZoneOut = new(0.16, 1);
    readonly Spring zl = new(0, ZoneIn, 0.3), zt = new(0, ZoneIn, 0.3), zr = new(0, ZoneIn, 0.3), zb = new(0, ZoneIn, 0.3), zo = new(0, ZoneIn);
    nint zoneFor;
    Spring[] Zones => [zl, zt, zr, zb, zo];

    void Zone(Aim a, RECT from)
    {
        // it grows out of the window, and goes from place to place
        if (zo.Value < 0.05) { zl.Snap(from.Left); zt.Snap(from.Top); zr.Snap(from.Right); zb.Snap(from.Bottom); }
        ToZone(a.At, 1, ZoneIn);
    }
    void ZoneAway(RECT to) => ToZone(to, 0, ZoneOut);
    void ZoneDone() => zo.To(0, Animated ? ZoneOut : SpringSpec.Reduced);
    void ToZone(RECT r, double o, SpringSpec s)
    {
        // with Reduce motion it comes and goes where it is
        if (!Animated) { if (o > 0) { zl.Snap(r.Left); zt.Snap(r.Top); zr.Snap(r.Right); zb.Snap(r.Bottom); } zo.To(o, SpringSpec.Reduced); return; }
        zl.To(r.Left, s); zt.To(r.Top, s); zr.To(r.Right, s); zb.To(r.Bottom, s); zo.To(o, s);
    }

    // ---- drawing -------------------------------------------------------------------------------------------------

    bool Animated => !cfg().ReduceMotion;
    double at; bool awake; bool still; double looked;
    readonly List<(IGlass glass, Standing group)> resting = new();

    void Wake() { if (!awake) { awake = true; at = clock.Now; } }
    /// <summary>Something is going on that's drawn anew with every refresh.</summary>
    public bool Moving => awake;
    /// <summary>Seconds until it has to look again whether the windows are where they were.</summary>
    public double NextWake => awake ? 0 : Places.Groups.Count > 0 ? Math.Max(0, looked + LookEvery - clock.Now) : double.PositiveInfinity;
    const double LookEvery = 0.3;
    /// <summary>The window to keep pace with.</summary>
    public nint Subject => held != 0 ? held : stands != 0 ? stands : thrown;

    public void Tick()
    {
        double t = clock.Now;
        if (Places.Groups.Count > 0 && t - looked > LookEvery) { looked = t; if (held == 0 && !Sizing()) Places.Look(); }
        if (!awake) return;
        double dt = Math.Clamp(t - at, 0, 0.05); at = t;
        bool moving = false;
        if (held != 0) { moving = true; if (Now() is { } n && n.Start.Hwnd == held) Look(n, dt); }
        else if (stands != 0)
        {
            // joined, on its way to where it goes: the glass stays with it, closes and comes to rest
            if (desk.Frame(stands) is not { } f || t > until) EndGlass();
            else { near = near.Select(x => (x.h, desk.Frame(x.h) ?? x.at)).ToList(); moving = model.Step(dt, f, 0, near, true, Animated); if (!moving && Places.Groups.Any(g => g.At.ContainsKey(stands))) EndGlass(); moving = true; }
        }
        else if (thrown != 0) { if (last is { Together: true } l && cfg().ArrangeGlass) Along(l, dt); else if (desk.Frame(thrown) is { } f) model.Step(dt, f, GlassModel.Fast, [], false, Animated); moving = true; }
        else if (model.Held != 0) { moving = model.Step(dt, desk.Frame(model.Held) ?? default, GlassModel.Fast, [], false, Animated); if (!moving || !model.Any) { moving = true; EndGlass(); } }
        if (zoneFor != 0 && t > until) { zoneFor = 0; ZoneDone(); }
        foreach (var z in Zones) moving |= z.Step(dt);
        moving |= zoneFor != 0;

        Drag();
        moving |= Rest();
        if (picker != null && !picker.Step(dt) && !picking) { picker.Dispose(); picker = null; } else moving |= picker != null;
        if (!moving) awake = false;
    }

    void Drag()
    {
        nint h = held != 0 ? held : model.Held != 0 ? model.Held : zoneFor != 0 ? zoneFor : last?.Start.Hwnd ?? 0;
        bool zone = zo.Value > 0.01, any = cfg().ArrangeGlass && model.Any;
        if (h == 0 || !zone && !any) { sheet?.Hide(); return; }
        if (sheet == null && (sheet = MakeGlass()) == null) return;
        drops.Clear(); if (any) model.Drops(drops, scale, Round);
        ZonePane? z = zone ? new ZonePane((float)zl.Value, (float)zt.Value, (float)zr.Value, (float)zb.Value, Math.Max(Round, 4) * scale, (float)Math.Clamp(zo.Value, 0, 1)) : null;
        sheet.Under(h); sheet.Show(drops, any ? model.Others : [], Round, scale, any ? model.Shown : 0, z);
    }

    /// <summary>The glass around windows that stand together. Drawn anew only when one of them moves.</summary>
    bool Rest()
    {
        bool sizing = Sizing();
        if (still && !sizing) return false;
        still = true;
        var show = cfg().ArrangeGlass ? Places.Groups.Where(g => !adopted.Contains(g) && !(model.Held != 0 && g.At.ContainsKey(model.Held))).ToList() : [];
        while (resting.Count > show.Count) { resting[^1].glass?.Dispose(); resting.RemoveAt(resting.Count - 1); }
        for (int i = 0; i < show.Count; i++)
        {
            if (i == resting.Count) resting.Add((MakeGlass(), null));
            var g = show[i]; var glass = resting[i].glass; resting[i] = (glass, g); if (glass == null) continue;
            var at = g.At.Select(a => sizing ? desk.Frame(a.Key) ?? a.Value : a.Value).ToList();
            float k = Places.ScreenAt(at[0].Left + at[0].Width / 2, at[0].Top + at[0].Height / 2)?.Scale ?? 1;
            var l = new List<Goo.Drop>(); GlassModel.Still(l, at, k, Round);
            glass.Under(Lowest(g.At.Keys)); glass.Show(l, [], Round, k, 1, null, !sizing);
        }
        return sizing;
    }
    /// <summary>The one of these that's under the others.</summary>
    public Func<IEnumerable<nint>, nint> Lowest = l => l.First();

    /// <summary>Off, or the settings changed: everything drawn goes.</summary>
    public void Clear()
    {
        held = 0; aim = null; EndGlass(); foreach (var z in Zones) z.Snap(0); zoneFor = 0; picking = false;
        picker?.Dispose(); picker = null; sheet?.Dispose(); sheet = null;
        foreach (var r in resting) r.glass?.Dispose(); resting.Clear(); still = false; awake = false; Places.Held = 0;
        if (Places.Groups.Count > 0) Wake();
    }
    public void Dispose() => Clear();
}
