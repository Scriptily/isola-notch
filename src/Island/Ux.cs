using System.Numerics;
using Isola.Render;
using Vortice.Mathematics;
using Box = Isola.Render.Box;
using FontWeight = Vortice.DirectWrite.FontWeight;

namespace Isola.Island;

public enum CursorKind { Arrow, Hand, IBeam }

/// <summary>
/// Immediate-mode interaction: each frame, views declare their interactive
/// zones while drawing; input between frames is hit-tested against the zones of
/// the last drawn frame. Every zone gets hover and press springs for free, which
/// is what makes buttons react the way Apple's do (lift on hover, squish on
/// press, spring back on release).
/// </summary>
public sealed partial class Ux
{
    public sealed class Zone
    {
        public string Id; public Box Box; public float Radius;
        /// <summary>A finger pressing and holding it (what a right-click or Ctrl+click is to a mouse).</summary>
        public Action Hold;
        public Action Click; public Action<float, float, bool> Drag;   // x, y, final
        public Action<float, bool> Wheel;   // delta, horizontal
        public CursorKind Cursor = CursorKind.Hand;
        public bool Horizontal;   // also takes sideways scrolling (otherwise that falls through to tab swiping)
        public string Tooltip;
        /// <summary>Tab comes to it after everything else (quitting the app, drawn before the page's own controls).</summary>
        public bool TabLast;
        /// <summary>
        /// A surface other controls sit on (a notice, the strip its buttons are in). A finger that lands on it just
        /// beside one of them meant that one.
        /// </summary>
        public bool Backing;
        /// <summary>How far one wheel notch (120) scrolls this zone, in DIPs: a finger scrolls it at the same rate.</summary>
        public float ScrollPx = 50;
        /// <summary>Scrolls by steps whatever the delta (search results): a finger sends a notch every ScrollPx.</summary>
        public bool Notched;
        /// <summary>A scroll area with more than fits (the default): the keyboard scrolls it.</summary>
        public bool Overflows = true;
        /// <summary>Whether it has anywhere left to go that way (the wheel's sign: up is positive). A scroll that starts where it hasn't is for the page around it.</summary>
        public Func<float, bool> Goes;
        /// <summary>The part of a list that shows: pressed past it, a row half scrolled out isn't the one meant.</summary>
        internal Box? Seen;
        internal bool Away(float x, float y) => Seen is { } s && !s.Contains(x, y);
        /// <summary>Its wheel changes a value (a slider, a light's brightness) and scrolls nothing: only with Shift held.</summary>
        public bool WheelSets;
        /// <summary>A popup's surroundings: a press on them closes it, and the keyboard stays in what's above them.</summary>
        public bool Covers;
        /// <summary>A handle only a pointer has a use for (a scroll bar, a color wheel): the keyboard passes it by.</summary>
        public bool MouseOnly;
        /// <summary>The keyboard stops on it though it takes no press itself, or lies under other controls (a row that shows its buttons).</summary>
        public bool Keyed;
        /// <summary>There for the keyboard alone: presses go through it (the words of a notice, whose click the island itself answers).</summary>
        public bool KeysOnly;
        /// <summary>Takes you back a level (a detail's x): Escape does it too.</summary>
        public bool Back;
        /// <summary>A row of tabs, with the buttons beside it: one stop for Tab, with the arrows moving along it.</summary>
        public string Group;
        /// <summary>Where the keyboard starts in a popup or a part of the window: the one chosen now.</summary>
        public bool First;
        /// <summary>Starts typing in it, for a text box.</summary>
        public Action Edit;
        /// <summary>What Enter does where a click does nothing: a volume's slider mutes it.</summary>
        public Action Enter;
        /// <summary>A step up (1) or down (-1), for a slider or a light: Shift with Left and Right, + and -.</summary>
        public Action<int> Adjust;
        /// <summary>A slider: Page Up and Page Down move it by more.</summary>
        public bool Slides;
        /// <summary>
        /// Left and Right change it without Shift (the row of themes, the color wheel). Not a slider: there was no way
        /// off it to what's beside it, and passing over a volume changed it.
        /// </summary>
        public bool Arrows;
        /// <summary>Moves it a place along its list with Ctrl and an arrow, for what the mouse drags.</summary>
        public Action<int> Nudge;
        /// <summary>What the Delete key does to it (without one, its own x or trash button).</summary>
        public Action Delete;
        /// <summary>What's drawn of it, where that's smaller than what takes the press: the keyboard's outline goes round this.</summary>
        public Box Look; public float LookRadius;
        internal float PanRest;
        internal Box? In;   // the scrolling list it was drawn into
    }

    readonly List<Zone> building = new();
    List<Zone> live = new();
    internal IReadOnlyList<Zone> LiveForTest => live;
    internal IReadOnlyList<Zone> DrawnForTest => building;
    /// <summary>How many zones are in this frame so far (to mark where a block of controls starts).</summary>
    public int ZoneCount => building.Count;
    /// <summary>The zones of the last frame drawn (tests).</summary>
    internal IReadOnlyList<Zone> Zones => live;
    /// <summary>The zones added since <paramref name="from"/> stop answering clicks and drags (a setting that's off).</summary>
    public void Inert(int from)
    {
        // the zones being drawn this frame (it changed last frame's, already replaced: the controls kept working)
        for (int i = from; i < building.Count; i++) { var z = building[i]; if (z.WheelSets) z.Wheel = null; z.Click = null; z.Drag = null; z.Hold = null; z.Edit = null; z.Enter = null; z.Adjust = null; z.Nudge = null; z.Delete = null; z.Keyed = false; z.Cursor = CursorKind.Arrow; z.Tooltip = null; }
    }
    readonly Dictionary<string, Spring> springs = new();
    readonly HashSet<string> touched = new();
    public Canvas C;
    public float MouseX = -1e4f, MouseY = -1e4f;
    public bool MouseInside;
    public string Hot { get; private set; }
    public string Pressed { get; private set; }
    public string Dragging { get; private set; }
    float pressX, pressY;
    public bool ReduceMotion;
    public Action RequestFrame = () => { };
    public Func<double> Now = () => 0;

    public Ux() => Dust = new(this);
    /// <summary>What's deleted from a list crumbles.</summary>
    public readonly Dust Dust;

    public void BeginFrame(Canvas c) { C = c; building.Clear(); Dust.Begin(); }

    /// <summary>
    /// Forget the last frame's click targets right now - called the moment a
    /// page or tab changes, so the old page's buttons can't be pressed in the
    /// gap before the next frame is drawn.
    /// </summary>
    /// <summary>Every animation straight to where it's going (no frames in between).</summary>
    public void SnapAll() { foreach (var s in springs.Values) s.Snap(s.Target); }

    /// <summary>Drops the zones added since <paramref name="from"/> (controls laid out off screen, to be measured).</summary>
    public void DropZonesFrom(int from) { if (from < building.Count) building.RemoveRange(from, building.Count - from); }
    /// <summary>Of the zones added since <paramref name="from"/>, keeps only those centered inside <paramref name="b"/>.</summary>
    public void KeepZonesWithin(int from, Box b)
    {
        for (int i = building.Count - 1; i >= from; i--)
            if (!b.Contains(building[i].Box.CX, building[i].Box.CY)) building.RemoveAt(i);
    }
    /// <summary>The zones added since <paramref name="from"/> are rows of a list: the pointer finds them only where the list shows, the keyboard past its ends too.</summary>
    public void SeenWithin(int from, Box b) { for (int i = from; i < building.Count; i++) building[i].Seen = b; }
    public void ClearZones() { live = new List<Zone>(); Pressed = null; Dragging = null; Hot = null; }
    /// <summary>
    /// Test harness only (ISOLA_ZONES): after each frame whose click
    /// targets changed, write them to this file in screen pixels, so a live
    /// click-through can press every control by its id instead of guessing
    /// where a spring-animated layout put it.
    /// </summary>
    public string DumpFile;
    public Func<(float x, float y, float scale)> Origin;
    string dumped;

    void Dump()
    {
        if (DumpFile == null || Origin == null) return;
        var (ox, oy, sc) = Origin();
        var sb = new System.Text.StringBuilder();
        foreach (var z in live)
            sb.Append(z.Id).Append('\t').Append((int)(ox + z.Box.CX * sc)).Append('\t').Append((int)(oy + z.Box.CY * sc))
              .Append('\t').Append((int)(z.Box.W * sc)).Append('\t').Append((int)(z.Box.H * sc)).Append('\n');
        string s = sb.ToString();
        if (s == dumped) return;
        dumped = s;
        try { File.WriteAllText(DumpFile + ".tmp", s); File.Move(DumpFile + ".tmp", DumpFile, true); } catch { }
    }

    public void EndFrame()
    {
        var was = live;
        live = new List<Zone>(building);
        Dump();
        KeepFocus(was);
        // keep springs for zones still drawn; let the rest finish and be dropped
        foreach (var k in springs.Keys.ToList())
            if (!touched.Contains(k) && springs[k].Settled) springs.Remove(k);
        // from here on, not from the next frame's start: one asked for just before a frame begins (the clipboard panel's
        // own way in) was forgotten once it settled, and at the next frame the panel faded in all over again
        touched.Clear();
        // not drawn any more (scrolled away, another tab): covered again when it's back
        foreach (var (id, r) in rests) if (r.frame != framesEnded) rests.Remove(id);
        framesEnded++;
        RecomputeHot();
    }

    /// <summary>
    /// A text box's zone. The mouse works in it as a drag from the press, so dragging selects text and a quick second
    /// click selects a word; a box that only took clicks could place the caret and nothing more (Ctrl+A was the only
    /// way to select). <paramref name="focus"/> runs on the press, <paramref name="shift"/> says whether Shift is held.
    /// </summary>
    public Zone TextField(string id, Box b, TextBox tb, Action focus, Func<double> now, Func<bool> shift, float radius = 8)
    {
        var z = Add(id, b, null, radius, CursorKind.IBeam);
        z.Drag = (x, y, final) =>
        {
            focus?.Invoke();
            double t = now();
            tb.Touch(t);
            tb.Mouse(tb.IndexAt(x, y), final, shift(), t);
            RequestFrame();
        };
        z.Edit = () => { focus?.Invoke(); tb.Touch(now()); tb.ToEnd(); };
        return z;
    }

    public Zone Add(string id, Box b, Action click = null, float radius = 8, CursorKind cursor = CursorKind.Hand)
    {
        var z = new Zone { Id = id, Box = b, Click = click, Radius = radius, Cursor = cursor, In = C?.Scrolling };
        building.Add(z);
        return z;
    }

    /// <summary>A spring keyed by name, retargeted every frame it is used.</summary>
    /// <summary>Where an animation is now (tests).</summary>
    internal float AnimValue(string key) => springs.TryGetValue(key, out var s) ? (float)s.Value : float.NaN;
    public float Anim(string key, double target, SpringSpec spec, double eps = 0.002)
    {
        touched.Add(key);
        if (!springs.TryGetValue(key, out var s)) { s = new Spring(target, spec, eps); springs[key] = s; }
        if (ReduceMotion) spec = SpringSpec.Reduced;
        if (s.Target != target || s.Spec != spec) s.To(target, spec);
        return (float)s.Value;
    }
    /// <summary>A place in a list: like <see cref="Anim"/>, but it waits for what was just deleted to come apart first.</summary>
    public float Place(string key, double target, SpringSpec spec, double eps = 0.002) =>
        Anim(key, Dust.Waits && springs.TryGetValue(key, out var s) ? s.Target : target, spec, eps);
    /// <summary>Starts at <paramref name="from"/> the first time it is seen (entrance animations).</summary>
    public float AnimFrom(string key, double from, double target, SpringSpec spec)
    {
        if (!springs.ContainsKey(key)) springs[key] = new Spring(from, spec);
        return Anim(key, target, spec);
    }
    public void Kick(string key, double v) { if (springs.TryGetValue(key, out var s)) s.Kick(v); RequestFrame(); }
    public void Forget(string prefix) { foreach (var k in rests.Keys.Where(k => k.StartsWith(prefix)).ToList()) rests.Remove(k); foreach (var k in springs.Keys.Where(k => k.StartsWith(prefix)).ToList()) springs.Remove(k); }

    public bool Step(double dt)
    {
        bool moving = false;
        foreach (var s in springs.Values) moving |= s.Step(dt);
        return moving | Dust.Step(dt) | Resting(dt);
    }

    // ---- what's kept covered -----------------------------------------------------------------------------------

    /// <summary>How long the pointer rests on something covered before it shows.</summary>
    internal const double RestFor = 1;
    readonly Dictionary<string, (double rested, bool on, long frame)> rests = new();
    long framesEnded;

    /// <summary>
    /// Something not everyone around should read (a password, a key): drawn out of focus until it has been rested on for a
    /// second, and out of focus again as soon as it's left. Returns how far the rest has come, 0 to 1.
    /// </summary>
    /// <param name="on">it's rested on: the pointer is there, or the keyboard</param>
    /// <param name="room">what's covered stays inside; the blur of it runs out past that, or its sides would be cut off sharp</param>
    /// <param name="asked">it was asked for in so many words: at once</param>
    public float Covered(string id, bool on, Box room, Action draw, bool asked = false)
    {
        double rested = asked ? RestFor : on && rests.TryGetValue(id, out var r) && r.on ? r.rested : 0;
        rests[id] = (rested, on || asked, framesEnded);
        float seen = Math.Clamp(Anim("covered:" + id, rested >= RestFor ? 1 : 0, SpringSpec.Snappy), 0, 1);
        if (seen > 0.995f) draw();
        else C.Blurred(6.5f * (1 - seen), () => { C.ClipRect(room); draw(); C.Unclip(); });
        return (float)Math.Clamp(rested / RestFor, 0, 1);
    }

    /// <summary>The pointer or the keyboard is on it, or on one of its own buttons.</summary>
    public bool Over(string id) => Lit(id) || Hot != null && (Hot == id || Hot.StartsWith(id + ":", StringComparison.Ordinal));
    internal bool UncoveredForTest(string id) => rests.TryGetValue(id, out var r) && r.rested >= RestFor;

    /// <summary>The lock beside it, with a ring that fills while it's rested on.</summary>
    public void CoverLock(float cx, float cy, float rest, float a)
    {
        float open = rest >= 1 ? 1 : 0;
        C.Icon(open > 0 ? Glyph.Eye : Glyph.Lock, cx, cy, 12.5f, Col.White.A((0.6f + 0.3f * rest) * a));
        if (rest > 0.02f && rest < 1) C.Arc(cx, cy, 12, 0, MathF.PI * 2 * rest, Col.White.A(0.75f * a), 1.6f);
    }

    bool Resting(double dt)
    {
        bool any = false;
        foreach (var (id, r) in rests)
            if (r.on && r.rested < RestFor) { any = true; if (dt > 0) resting.Add((id, r.rested + dt)); }
        foreach (var (id, t) in resting) rests[id] = (t, true, rests[id].frame);
        resting.Clear();
        return any;
    }
    readonly List<(string id, double t)> resting = new();

    internal bool IsMoving(string key) => springs.TryGetValue(key, out var s) && !s.Settled;
    public string MovingKeys() => string.Join(",", springs.Where(kv => !kv.Value.Settled).Select(kv => kv.Key + "=" + kv.Value).Take(6));

    // A control inside a row or card (its id extends the parent's: "note:123:del"
    // in "note:123") keeps the parent hovered. Otherwise pointing at a hover-only
    // button ended the hover that drew it: a note's trash icon and a shelf item's
    // close button faded out as the pointer reached them, and the click missed.
    public float HoverT(string id) => Anim("hover:" + id, Lit(id) || Hot != null && (Hot == id || Hot.StartsWith(id + ":", StringComparison.Ordinal)) ? 1 : 0, SpringSpec.Snappy);
    public float PressT(string id) => Anim("press:" + id, Pressed == id && Hot == id ? 1 : 0, SpringSpec.Press);

    // ---- input -------------------------------------------------------------
    /// <summary>
    /// Topmost interactive zone under the point. Wheel-only zones (scroll areas) never take clicks. With
    /// <see cref="Slop"/> set (a finger is down), a point just outside every control goes to the nearest one.
    /// </summary>
    public Zone HitTest(float x, float y)
    {
        for (int i = live.Count - 1; i >= 0; i--)
        {
            var z = live[i];
            if (z.Click == null && z.Drag == null || z.KeysOnly || z.Away(x, y)) continue;
            if (!z.Box.Contains(x, y)) continue;
            return Small(z) ? Nearest(z, i, x, y) : z.Backing ? Beside(x, y, i + 1) ?? z : z;
        }
        return Beside(x, y, 0);
    }

    /// <summary>Under a finger, the control nearest the point within <see cref="Slop"/>, of those from <paramref name="from"/> up.</summary>
    Zone Beside(float x, float y, int from)
    {
        if (Slop <= 0) return null;
        Zone best = null; float bestD = Slop;
        for (int i = live.Count - 1; i >= from; i--)
        {
            var z = live[i];
            if (z.Click == null && z.Drag == null || z.Backing || z.KeysOnly || z.Away(x, y)) continue;
            float dx = Math.Max(0, Math.Max(z.Box.X - x, x - z.Box.Right)), dy = Math.Max(0, Math.Max(z.Box.Y - y, y - z.Box.Bottom));
            float d = MathF.Sqrt(dx * dx + dy * dy);
            if (d <= bestD) { best = z; bestD = d; }
        }
        return best;
    }

    /// <summary>
    /// The strip a notice's buttons sit in, between and around them: a press there missed a button, so it does nothing.
    /// It went through to the notice, which opened its app or closed. Added before the buttons, so it lies under them.
    /// </summary>
    public void Strip(string id, Box b) => Add(id, b, () => { }, 0, CursorKind.Arrow).Backing = true;

    static bool Small(Zone z) => z.Box.W <= 48 && z.Box.H <= 48;
    /// <summary>
    /// Icon buttons take presses a little outside the circle they draw, so two side by side share a strip: it goes to
    /// the one whose middle is nearer, not to whichever was drawn last.
    /// </summary>
    Zone Nearest(Zone hit, int from, float x, float y)
    {
        static float Far(Zone z, float x, float y) => (z.Box.CX - x) * (z.Box.CX - x) + (z.Box.CY - y) * (z.Box.CY - y);
        for (int i = from - 1; i >= 0; i--)
            if (live[i] is { Click: not null } q && Small(q) && q.Box.Contains(x, y) && Far(q, x, y) < Far(hit, x, y)) hit = q;
        return hit;
    }

    /// <summary>How far apart small buttons sit: <paramref name="mouse"/> for a pointer, a fingertip under a finger.</summary>
    public float Apart(float mouse) => TouchMode ? Math.Max(mouse, FingerApart) : mouse;
    public const float FingerApart = 42;

    /// <summary>A fingertip covers more than a pointer: while one is down, controls take presses this far outside them.</summary>
    public float Slop;
    /// <summary>
    /// The last input was a finger (until the mouse really moves). Controls that otherwise appear only on
    /// hover (a shelf item's remove button, a note's delete) stay visible: a finger can't hover to find them.
    /// </summary>
    public bool TouchMode;
    /// <summary>A finger is on it now. The mouse pointer is wherever it was left, so where that is says nothing.</summary>
    public bool FingerDown;
    public Zone PressedZone => Pressed == null ? null : live.FirstOrDefault(q => q.Id == Pressed);
    /// <summary>A zone by id, from this frame if it's been added yet, else the last.</summary>
    public Zone Find(string id) => building.FirstOrDefault(q => q.Id == id) ?? live.FirstOrDefault(q => q.Id == id);
    /// <summary>The last frame's zones, topmost last (for the trailer's pointer to find its way to a control by id).</summary>
    internal IReadOnlyList<Zone> LiveZones => live;
    /// <summary>The topmost scroll area under the point, if any.</summary>
    public Zone ScrollZoneAt(float x, float y)
    {
        for (int i = live.Count - 1; i >= 0; i--) if (live[i].Wheel != null && !live[i].WheelSets && live[i].Box.Contains(x, y)) return live[i];
        return null;
    }
    /// <summary>A finger moved <paramref name="dy"/> DIPs over a scroll area: the content follows it (down shows what's above).</summary>
    public void Pan(Zone z, float dy)
    {
        if (z?.Wheel == null || dy == 0) return;
        if (!z.Notched) z.Wheel(dy * 120 / z.ScrollPx, false);
        else
        {
            z.PanRest += dy;
            while (Math.Abs(z.PanRest) >= z.ScrollPx) { float s = Math.Sign(z.PanRest); z.Wheel(s * 120, false); z.PanRest -= s * z.ScrollPx; }
        }
        RequestFrame();
    }
    /// <summary>Puts a spring at <paramref name="v"/> without animating (a finger is holding it there).</summary>
    public void Snap(string key, double v) { if (springs.TryGetValue(key, out var s)) s.Snap(v); RequestFrame(); }
    /// <summary>Sets a spring moving at <paramref name="v"/> per second (a fling).</summary>
    public void SetVelocity(string key, double v) { if (springs.TryGetValue(key, out var s)) s.Velocity = v; RequestFrame(); }

    // ---- tooltips: the first waits, the ones after it show at once ----------
    string tipId; double tipSince; double tipCoolUntil = -1; bool tipShown, tipInstant;
    /// <summary>The first tooltip waits this long, so tips don't flash while the pointer passes over controls.</summary>
    public const double TipDelay = 0.4;   // 600 ms felt slow in use
    /// <summary>After a tip closes, the next one within this long shows at once.</summary>
    public const double TipWarm = 0.3;
    /// <summary>
    /// The tooltip to draw now, if any, and whether it should animate in (only the first after a pause
    /// does; moving along a row of controls, each tip just appears). Never while pressing, or for touch.
    /// </summary>
    public (Zone zone, bool animate)? Tip(double now)
    {
        string on = focusShown ? focusId : MouseInside ? Hot : null;
        var z = on == null || Pressed != null ? null : live.FirstOrDefault(q => q.Id == on && !string.IsNullOrEmpty(q.Tooltip));
        if (z == null)
        {
            if (tipShown) tipCoolUntil = now + TipWarm;
            tipShown = false; tipId = null;
            return null;
        }
        if (z.Id != tipId)
        {
            tipInstant = tipShown || now < tipCoolUntil;
            tipId = z.Id; tipSince = now; tipShown = false;
        }
        if (!tipInstant && now - tipSince < TipDelay) return null;
        tipShown = true;
        return (z, !tipInstant);
    }
    string fadeId, fadeText; Box fadeAnchor;
    /// <summary>
    /// The tooltip to draw this frame and how far it has appeared: it comes in from 97% (or at once along a row),
    /// and when the pointer leaves it fades back out the same way (it vanished in one frame, unlike the popovers).
    /// </summary>
    public (string text, Box anchor, float appear)? TipFrame(double now)
    {
        if (Tip(now) is { } t)
        {
            if (t.zone.Id != fadeId) { fadeId = t.zone.Id; Forget("tip:in"); }
            fadeText = t.zone.Tooltip; fadeAnchor = t.zone.Box;
            return (fadeText, fadeAnchor, AnimFrom("tip:in", t.animate ? 0 : 1, 1, SpringSpec.Content));
        }
        if (fadeId == null) return null;
        float a = AnimFrom("tip:in", 1, 0, SpringSpec.Snappy);
        if (a < 0.02f) { fadeId = null; Forget("tip:in"); return null; }
        return (fadeText, fadeAnchor, a);
    }
    /// <summary>When a waiting tooltip is due (to wake for it), or never.</summary>
    public double TipDue => tipId != null && !tipShown && !tipInstant ? tipSince + TipDelay : double.PositiveInfinity;

    void RecomputeHot()
    {
        string h = MouseInside && !focusShown ? HitTest(MouseX, MouseY)?.Id : null;
        if (Dragging != null) h = Dragging;
        if (h != Hot) { Hot = h; if (h != hintOn) hintOn = null; RequestFrame(); }
    }

    public CursorKind CursorAt(float x, float y) => HitTest(x, y)?.Cursor ?? CursorKind.Arrow;

    /// <summary>The pointer is inside this box (and in the window).</summary>
    public bool PointerIn(Box b) => MouseInside && b.Contains(MouseX, MouseY);
    string overList;

    public void Move(float x, float y)
    {
        // a pointer nudged by the desk isn't the mouse being used
        if (focusShown && Math.Abs(x - keyX) + Math.Abs(y - keyY) > 6) HideFocus();
        MouseX = x; MouseY = y; MouseInside = true;
        string over = ScrollZoneAt(x, y)?.Id;
        if (over != overList) { overList = over; RequestFrame(); }   // into or out of a list: its scroll bar wakes or dims
        if (Dragging != null)
        {
            var z = live.FirstOrDefault(q => q.Id == Dragging);
            z?.Drag?.Invoke(x, y, false);
            RequestFrame();
        }
        else if (Pressed != null && Math.Abs(x - pressX) + Math.Abs(y - pressY) > 4)
        {
            var z = live.FirstOrDefault(q => q.Id == Pressed);
            if (z?.Drag != null) { Dragging = Pressed; z.Drag(x, y, false); }
        }
        RecomputeHot();
    }

    public void Leave() { MouseInside = false; if (Dragging == null) { Pressed = null; } RecomputeHot(); }

    /// <returns>true when a zone took the press.</returns>
    public bool Down(float x, float y)
    {
        Move(x, y);
        var z = HitTest(x, y);
        if (z == null) return false;
        Pressed = z.Id; pressX = x; pressY = y;
        HideFocus(); if (Usable(z)) focusId = z.Id;   // the keys go on from here
        if (z.Drag != null && z.Click == null) { Dragging = z.Id; z.Drag(x, y, false); }
        RequestFrame();
        return true;
    }

    /// <returns>true when a zone handled the release.</returns>
    public bool Up(float x, float y)
    {
        bool handled = false;
        if (Dragging != null)
        {
            var z = live.FirstOrDefault(q => q.Id == Dragging);
            z?.Drag?.Invoke(x, y, true);
            handled = true;
        }
        else if (Pressed != null)
        {
            // a finger that didn't travel lets go of what it pressed: the first tap spreads small buttons apart, and
            // the pressed one is no longer quite under it
            var z = Slop > 0 ? PressedZone : HitTest(x, y);
            if (z != null && z.Id == Pressed) { z.Click?.Invoke(); handled = true; }
        }
        Pressed = null; Dragging = null;
        RecomputeHot();
        RequestFrame();
        return handled;
    }

    /// <summary>
    /// The wheel scrolls the topmost list under the pointer, and never changes a slider or a light it passes on the way:
    /// with Shift held it does that, and only that. Given <paramref name="now"/>, a scroll keeps going to the zone it
    /// started on while the notches keep coming (as browsers do): a list that comes under the pointer doesn't stop the
    /// page, and a list at its end doesn't send the rest of the scroll to the page.
    /// </summary>
    public bool WheelAt(float x, float y, float delta, bool horizontal, double now = double.NaN, bool shift = false)
    {
        bool Takes(Zone q) => q.Wheel != null && (!horizontal || q.Horizontal) && q.Box.Contains(x, y);
        Zone set = null;   // the slider or light there, unless a popup lies over it
        for (int i = live.Count - 1; i >= 0; i--)
        {
            if (Takes(live[i])) { if (live[i].WheelSets) set = live[i]; break; }
            if (live[i].Covers && live[i].Box.Contains(x, y)) break;
        }
        var z = shift ? set : null;
        if (!shift && wheelPage && now - wheelAt < LatchSeconds && Math.Abs(x - wheelX) + Math.Abs(y - wheelY) < 12 && Layer(live) < 0) { wheelAt = now; return false; }
        if (z == null && !double.IsNaN(now) && now - wheelAt < LatchSeconds && wheelZone != null) z = live.FirstOrDefault(q => q.Id == wheelZone && !q.WheelSets && Takes(q));
        for (int i = live.Count - 1; z == null && i >= 0; i--) if (!live[i].WheelSets && Takes(live[i]) && live[i].Goes?.Invoke(delta) != false) z = live[i];
        // the wheel did nothing at all: the slider under it says what would
        if (!shift && set != null && Page == null && z is not { Overflows: true }) { hintOn = set.Id; RequestFrame(); }
        else if (shift && z == set) hintOn = null;
        wheelZone = z?.Id; wheelAt = now; wheelX = x; wheelY = y; wheelPage = z == null && Page != null;
        if (z == null) return false;
        z.Wheel(delta, horizontal); RequestFrame(); return true;
    }
    /// <summary>How long after its last notch a scroll still belongs to the zone it started on.</summary>
    public const double LatchSeconds = 0.5;
    bool shifted;   // a slider was changed with Shift and an arrow: no more need to say how
    bool wheelPage; float wheelX, wheelY;   // the scroll is the page's, and where the pointer was
    string wheelZone, hintOn; double wheelAt = double.NegativeInfinity;
    /// <summary>
    /// The wheel was tried on this one without Shift: said until the pointer leaves it. On a timer, coming back to the
    /// slider before it ran out showed the tip for the moment that was left.
    /// </summary>
    public string WheelHint(string id) => hintOn == id ? "Hold Shift and scroll to change it" : null;

    public void CancelPress() { Pressed = null; Dragging = null; }

    // ---- widgets -----------------------------------------------------------
    /// <summary>
    /// Round icon button: soft highlight on hover, squish on press, a little
    /// glow when <paramref name="accent"/> is set.
    /// </summary>
    public Zone IconButton(string id, float cx, float cy, float size, char glyph, Action click, Color4? accent = null, float glyphSize = 0,
                           bool enabled = true, Color4? fg = null, string tooltip = null)
    {
        // the target is at least MinHit across, however small the drawn circle:
        // a 26 px button was easy to miss by a pixel or two
        float hit = Math.Max(size, MinHit);
        Zone zone = null;
        if (enabled) { var z = zone = Add(id, Box.Centered(cx, cy, hit, hit), click, hit / 2); z.Tooltip = tooltip; z.Look = Box.Centered(cx, cy, size, size); }
        float h = HoverT(id), p = PressT(id);
        // the highlight stays inside the button's own footprint (plus a hair of
        // glow), so a button near an edge never bleeds past the island
        float s = (1 + 0.04f * h) * (1 - 0.03f * p);   // a press takes 3% off, hovered or not
        var bg = accent ?? Col.White;
        if (accent.HasValue) C.Circle(cx, cy, size / 2 * s * (1.08f + 0.04f * h), accent.Value.A(0.14f + 0.12f * h));
        C.Circle(cx, cy, size / 2 * s, bg.A(accent.HasValue ? 0.22f + 0.12f * h : 0.0f + 0.13f * h + 0.08f * p));
        SwapIcon(id, glyph, cx, cy, (glyphSize > 0 ? glyphSize : size * 0.42f) * s, (fg ?? Col.White).A(enabled ? 0.92f + 0.08f * h : 0.35f));
        return zone;
    }

    /// <summary>Smallest click target for a round icon button, in DIPs.</summary>
    public const float MinHit = 36;

    readonly Dictionary<string, (char now, char was)> glyphs = new();

    /// <summary>
    /// An icon that changes (play to pause, muted to not) crossfades with a
    /// little blur and a slight scale (the new one grows in from 0.9, the old
    /// one shrinks toward it), so it reads as one shape changing rather than two
    /// icons overlapping for a frame.
    /// </summary>
    public void SwapIcon(string id, char glyph, float cx, float cy, float size, Color4 color)
    {
        if (!glyphs.TryGetValue(id, out var g)) g = (glyph, glyph);
        if (g.now != glyph) { g = (glyph, ReduceMotion ? glyph : g.now); springs.Remove("swap:" + id); if (!ReduceMotion) AnimFrom("swap:" + id, 0, 1, SpringSpec.Snappy); }
        glyphs[id] = g;
        float t = g.was == glyph || ReduceMotion ? 1 : Anim("swap:" + id, 1, SpringSpec.Snappy);
        if (t >= 0.995f) { C.Icon(glyph, cx, cy, size, color); return; }
        t = Math.Clamp(t, 0, 1);
        C.Blurred(4 * t, () => C.Icon(g.was, cx, cy, size * (1 - 0.1f * t), color), 1 - t);
        C.Blurred(4 * (1 - t), () => C.Icon(glyph, cx, cy, size * SwapInScale(t), color), t);
    }

    /// <summary>The incoming icon's scale as a swap runs (0 to 1): from 0.9 up to its size.</summary>
    internal static float SwapInScale(float t) => 0.9f + 0.1f * Math.Clamp(t, 0, 1);

    readonly Dictionary<string, (string now, string was, double at, float size, float wasSize)> rolls = new();
    public const double RollStagger = 0.03, RollTime = 0.26;

    /// <summary>
    /// A number that changes rolls only the characters that changed: each old one slides up and blurs away as the new
    /// one comes up from below, left to right <see cref="RollStagger"/> apart; the ones that stay don't move. Centered
    /// in <paramref name="b"/>. (Isola's digits are tabular, so a changed digit never shifts its neighbors.)
    /// A longer or shorter one (50:00 to 1:00:00) lines up from its right end, as numbers do: what both have glides to
    /// its new place and size as the rest rolls in or out at the left. (It used to change in one frame.)
    /// </summary>
    public void RollingText(string id, string text, Box b, float size, Color4 color, FontWeight weight)
    {
        double now = Now();
        if (!rolls.TryGetValue(id, out var r)) r = (text, text, double.NegativeInfinity, size, size);
        if (r.now != text) r = (text, r.now, ReduceMotion ? double.NegativeInfinity : now, size, r.size);
        rolls[id] = r;
        if (r.was.Length == 0 || text.Length == 0 || double.IsNegativeInfinity(r.at)) { C.Text(text, b, size, color, weight, HAlign.Center); return; }
        // each character's middle, from the middle of the box, and its width
        (float mid, float w)[] Places(string s, float at)
        {
            var p = new (float, float)[s.Length]; float left = -C.Measure(s, at, weight).w / 2, x = 0;
            for (int i = 0; i < s.Length; i++) { float to = C.Measure(s[..(i + 1)], at, weight).w; p[i] = (left + (x + to) / 2, to - x); x = to; }
            return p;
        }
        int n = text.Length, m = r.was.Length;
        var next = Places(text, size); var had = n == m && r.wasSize == size ? next : Places(r.was, r.wasSize);
        float grown = r.wasSize / size, glide = ReferenceEquals(had, next) ? 1 : RollT(0, now - r.at);
        // drawn at its new size and scaled from the old: text laid out at a new size each frame trembles
        float scale = grown + (1 - grown) * glide;
        var before = C.Transform;
        if (scale != 1) C.Transform = Matrix3x2.CreateScale(scale, scale, new Vector2(b.CX, b.CY)) * before;
        int order = 0; bool moving = glide < 1;
        for (int fromRight = Math.Max(n, m) - 1; fromRight >= 0; fromRight--)
        {
            int i = n - 1 - fromRight, j = m - 1 - fromRight;
            // one that only the new or the old has goes along with the first that both have
            float z = i >= 0 ? next[i].mid : next[0].mid - (had[m - n].mid - had[j].mid) / grown;
            float a = j >= 0 ? had[j].mid : had[0].mid - (next[n - m].mid - next[i].mid) * grown;
            float w = i >= 0 ? next[i].w : had[j].w / grown;
            var cell = Box.Centered(b.CX + (a + (z - a) * glide) / scale, b.CY, w + 4, b.H);
            if (i >= 0 && j >= 0 && text[i] == r.was[j]) { C.Text(text[i].ToString(), cell, size, color, weight, HAlign.Center); continue; }
            float k = RollT(order++, now - r.at);
            moving |= k < 1;
            float dy = size * 0.55f;
            if (j >= 0 && k < 0.995f) { string from = r.was[j].ToString(); C.Blurred(3 * k, () => C.Text(from, cell.Offset(0, -dy * k), size, color, weight, HAlign.Center), 1 - k); }
            if (i >= 0) { string to = text[i].ToString(); C.Blurred(3 * (1 - k), () => C.Text(to, cell.Offset(0, dy * (1 - k)), size, color, weight, HAlign.Center), k); }
        }
        C.Transform = before;
        if (moving) RequestFrame();
    }

    /// <summary>The <paramref name="order"/>th changed character's roll, 0 to 1, <paramref name="since"/> the change: eased out.</summary>
    internal static float RollT(int order, double since)
    {
        double k = Math.Clamp((since - order * RollStagger) / RollTime, 0, 1);
        return (float)(1 - Math.Pow(1 - k, 3));
    }

    readonly Dictionary<string, (string now, string was)> labels = new();

    /// <summary>
    /// A label that changes ("5m ago", then "Copied"): the old words blur out (4 px) as the new ones come in out of
    /// the same blur, in one place, instead of the text snapping.
    /// </summary>
    public void SwapText(string id, string text, Box b, float size, Color4 color, FontWeight weight, HAlign align)
    {
        if (!labels.TryGetValue(id, out var g)) g = (text, text);
        if (g.now != text) { g = (text, ReduceMotion ? text : g.now); springs.Remove("swaptext:" + id); if (!ReduceMotion) AnimFrom("swaptext:" + id, 0, 1, SpringSpec.Snappy); }
        labels[id] = g;
        float t = g.was == text || ReduceMotion ? 1 : Anim("swaptext:" + id, 1, SpringSpec.Snappy);
        if (t >= 0.995f) { C.Text(text, b, size, color, weight, align); return; }
        t = Math.Clamp(t, 0, 1);
        C.Blurred(4 * t, () => C.Text(g.was, b, size, color, weight, align), 1 - t);
        C.Blurred(4 * (1 - t), () => C.Text(text, b, size, color, weight, align), t);
    }

    /// <summary>Text button / chip.</summary>
    public void Pill(string id, Box b, string text, Action click, Color4 tint, char glyph = '\0', bool selected = false, float fontSize = 12.5f)
    {
        Add(id, b, click, b.H / 2);
        float h = HoverT(id), p = PressT(id);
        float s = 1 - 0.03f * p;
        var bb = b.Scale(s);
        C.Fill(bb, tint.A(selected ? 0.9f : 0.16f + 0.12f * h), bb.H / 2);
        // selected, the fill is nearly solid: dark ink on a light one, white on a dark one (a red or a deep accent)
        var fg = selected ? Col.InkOn(tint, 0.9f) : Col.White;
        float need = (glyph == '\0' ? 0 : PillIcon) + C.Measure(text, fontSize, FontWeight.SemiBold).w + 2 * PillMinPad;
        if (need > b.W + 0.5f && tooNarrow.Add(id)) Isola.App.Log.D("ux", $"pill {id} is {b.W:0} px wide, its \"{text}\" needs {need:0}: cut");
        if (glyph == '\0') { C.Text(text, new Box(bb.X + PillMinPad, bb.Y, bb.W - 2 * PillMinPad, bb.H), fontSize, fg.A(0.95f), FontWeight.SemiBold, HAlign.Center); return; }
        // the icon and its label centered together: whatever width the caller gave, the room left over is split
        // evenly on both sides (drawn from the left edge, a pill wider than its label had all the spare room on its
        // right, and every hand-picked width showed it)
        // in a tight pill the padding gives way before the label does (it's only cut once even 6 px a side won't fit)
        float tw = C.Measure(text, fontSize, FontWeight.SemiBold).w;
        float gx = Math.Max(bb.X + PillMinPad, bb.CX - (PillIcon + tw) / 2);
        C.Icon(glyph, gx + 6.5f, bb.CY, 13, fg);
        C.Text(text, new Box(gx + PillIcon, bb.Y, bb.Right - PillMinPad - gx - PillIcon + 1, bb.H), fontSize, fg.A(0.95f), FontWeight.SemiBold, HAlign.Left);
    }

    /// <summary>A pill's inside padding on each side, and the room its icon takes before the label.</summary>
    public const float PillPad = 13, PillIcon = 18, PillMinPad = 6;
    static readonly HashSet<string> tooNarrow = new();

    /// <summary>The width a Pill needs for its label (and glyph), with the same room on both sides.</summary>
    public float PillWidth(string text, bool glyph, float fontSize = 12.5f) =>
        2 * PillPad + (glyph ? PillIcon : 0) + C.Measure(text, fontSize, FontWeight.SemiBold).w + 2;

    /// <summary>Horizontal slider / progress scrubber. Calls onChange with 0..1 while dragging and once more with final=true.</summary>
    /// <param name="locked">Why it can't be changed: it only shows, and says this under the pointer.</param>
    /// <param name="level">How loud it is now, 0..1 of the track: a second line hanging just under the slider's own.</param>
    public float Slider(string id, Box track, float value, Action<float, bool> onChange, Color4 fill, float thickness = 5, bool knobAlways = false, float wheelStep = 0, Action enter = null, float keyStep = 0.05f, float level = 0, Color4 levelFill = default, string locked = null)
    {
        var z = Add(id, track.Inset(0, -8), null, 6);
        z.Drag = (x, y, fin) => onChange(Math.Clamp((x - track.X) / track.W, 0, 1), fin);
        // a level (volume) moves a step per wheel notch; a position (a song's) doesn't, a scroll would lose your place
        // (notches faster than the frames add up: each starts from where the last one left it, not from this frame's value)
        float cur = value;
        float step = wheelStep > 0 ? wheelStep : keyStep;
        z.Enter = enter; z.Slides = true;
        z.Adjust = by => { cur = Math.Clamp(cur + by * step, 0, 1); onChange(cur, true); };
        z.Look = track.Inset(-3, Math.Min(0, (track.H - 14) / 2)); z.LookRadius = 7;
        if (wheelStep > 0) z.WheelSets = true;
        z.Tooltip = WheelHint(id) ?? (focusShown && focusId == id && !shifted ? "Shift with Left or Right changes it" : null);
        if (wheelStep > 0) z.Wheel = (d, hz) => { cur = Math.Clamp(cur + Math.Sign(d) * wheelStep * Math.Max(1, Math.Abs(d) / 120f), 0, 1); onChange(cur, true); };
        // (a click that does nothing: the pointer finds it, for the tip)
        if (locked != null) { z.Drag = null; z.Wheel = null; z.WheelSets = false; z.Adjust = null; z.Enter = null; z.Slides = false; z.Click = () => { }; z.Cursor = CursorKind.Arrow; z.MouseOnly = true; z.Tooltip = locked; }
        float h = locked != null ? 0 : HoverT(id), d = Anim("drag:" + id, Dragging == id ? 1 : 0, SpringSpec.Snappy);
        float th = thickness * (1 + 0.6f * Math.Max(h, d));
        var bar = new Box(track.X, track.CY - th / 2, track.W, th);
        C.Fill(bar, Col.White.A(0.18f + 0.06f * h), th / 2);
        float v = Math.Clamp(value, 0, 1);
        if (v > 0) C.Fill(new Box(bar.X, bar.Y, Math.Max(th, bar.W * v), th), fill, th / 2);
        if (level > 0.003f)
        {
            // rounded ends need its own height in width: a level smaller than that fades in instead
            const float lh = 3; float lw = bar.W * Math.Min(level, 1);
            C.Fill(new Box(bar.X, bar.Bottom + 1.5f, Math.Max(lh, lw), lh), levelFill.A(Math.Min(1, lw / lh)), lh / 2);
        }
        float knob = knobAlways ? 1 : Math.Max(h, d);
        if (knob > 0.01f) C.Circle(bar.X + bar.W * v, bar.CY, (th * 0.9f + 3) * knob, Col.White.A(knob));
        return v;
    }

    /// <summary>iOS-style switch.</summary>
    public void Switch(string id, float x, float cy, bool on, Action toggle, Color4 accent)
    {
        var b = new Box(x, cy - 11, 40, 22);
        var z = Add(id, b.Inset(-4, -7), toggle, 18);   // a target taller than the 22 px track
        z.Look = b; z.LookRadius = 11;
        float t = Anim("sw:" + id, on ? 1 : 0, SpringSpec.Snappy);
        float p = PressT(id);
        C.Fill(b, Col.Mix(Col.Gray(0.32f), accent, t), 11);
        float kw = 18 + 5 * p;
        float kx = b.X + 2 + (b.W - 4 - kw) * t;
        C.Fill(new Box(kx, b.Y + 2, kw, 18), Col.White, 9);
    }
}

/// <summary>
/// Editable text: single-line (search) or multi-line (notes). Caret, selection,
/// word jumps, clipboard, undo. Typed input arrives through the island window,
/// which takes keyboard focus only while one of these is focused.
/// </summary>
public sealed class TextBox
{
    public string Text { get; private set; } = "";
    public int Caret { get; private set; }
    public int Anchor { get; private set; }
    public bool Multiline;
    public int MaxLength = 4000;
    public string Placeholder = "";
    /// <summary>The caret doesn't blink: in a window that draws only when something changes.</summary>
    public bool Steady;
    const float Clear = 2;   // the caret stands before the placeholder, not on its first letter
    public Action Changed;
    public Action Submit;
    public Action Escape;
    public Func<int, bool> SpecialKey;   // arrows etc. a view wants first (search list navigation)
    readonly Stack<(string, int)> undo = new(), redo = new();
    double lastTypeTime; bool apart;   // apart: the next change is a step of its own to undo, however soon after typing

    public void Set(string s, bool select = false)
    {
        // emptied (a note added, a search cleared): the words dissolve instead of vanishing in one frame
        if ((s ?? "").Length == 0 && Text.Trim().Length > 0) { Dissolving = Text; dissolveAt = double.NaN; shownBeforeClear = lastDrawn; }
        else if ((s ?? "").Length > 0) Dissolving = null;
        Text = s ?? ""; Caret = Text.Length; Anchor = select ? 0 : Caret;
        Changed?.Invoke();
    }

    /// <summary>The words of a box just cleared, while they dissolve (null otherwise).</summary>
    public string Dissolving { get; private set; }
    double dissolveAt;
    // when the box was last drawn, and when it had been as it was cleared: a box off screen then (Settings' search,
    // cleared by Enter as it leaves for a page and drawn as a plain label until clicked) dropped nothing, and its
    // fade waited to play the next time the box was clicked: the old words back for a frame, then dissolving
    double lastDrawn = double.NaN, shownBeforeClear = double.NaN;
    public const double DissolveWordGap = 0.045, DissolveWordTime = 0.24;

    /// <summary>
    /// One cleared word's moment, 0 (as it was) to 1 (gone): each word starts <see cref="DissolveWordGap"/> after the
    /// one before it and takes <see cref="DissolveWordTime"/>, eased out.
    /// </summary>
    internal static float DissolveT(int word, double since)
    {
        double k = Math.Clamp((since - word * DissolveWordGap) / DissolveWordTime, 0, 1);
        return (float)(1 - Math.Pow(1 - k, 3));
    }

    /// <summary>The caret at its end, nothing selected: where typing goes on from.</summary>
    public void ToEnd() { Caret = Anchor = Text.Length; }

    public bool HasSel => Anchor != Caret;
    (int a, int b) Sel => (Math.Min(Anchor, Caret), Math.Max(Anchor, Caret));

    void Snapshot(double now) { redo.Clear(); if (apart || now - lastTypeTime > 0.8 || undo.Count == 0) undo.Push((Text, Caret)); apart = false; lastTypeTime = now; if (undo.Count > 200) { var keep = undo.Take(100).Reverse().ToList(); undo.Clear(); foreach (var k in keep) undo.Push(k); } }

    void Replace(string ins, double now)
    {
        Snapshot(now);
        var (a, b) = Sel;
        if (!Multiline) ins = ins.Replace("\r", "").Replace("\n", " ");
        else ins = ins.Replace("\r\n", "\n").Replace('\r', '\n');
        // more than fits: what fits (a long paste did nothing at all, with no word about it)
        int room = MaxLength - (Text.Length - (b - a));
        if (ins.Length > room)
        {
            if (room <= 0) return;
            if (char.IsHighSurrogate(ins[room - 1])) room--;
            ins = ins[..room];
        }
        string t = Text[..a] + ins + Text[b..];
        Text = t; Caret = Anchor = a + ins.Length;
        Changed?.Invoke();
    }

    internal void InsertForTest(string s, double now = 0) => Replace(s, now);

    /// <summary>Text put in at the caret from elsewhere (a paste): a step of its own to undo.</summary>
    public void Insert(string s, double now) { apart = true; Replace(s, now); }
    /// <summary>What's selected, from and to; the same twice when nothing is.</summary>
    public (int From, int To) Selection => Sel;

    /// <summary>Tab types a tab here (no box does today: in search it switches to the actions).</summary>
    public bool AcceptsTab;

    public void Char(char ch, double now)
    {
        if (ch < 32 && !(ch == '\t' && AcceptsTab)) return;   // Tab moves (to a result's actions), it doesn't type
        // Ctrl+Backspace also sends DEL (127) as a character: typed, it was an invisible letter that kept an
        // "empty" box from showing its placeholder until the next Ctrl+Backspace took it out
        if (ch == '\x7f') return;
        Replace(ch.ToString(), now);
    }

    // one step is one character as it's seen: an emoji, a flag or a letter with its accents is several chars, and
    // Backspace took half of one, leaving a box in its place
    int Next(int i) => i >= Text.Length ? Text.Length : i + System.Globalization.StringInfo.GetNextTextElementLength(Text, i);
    int Prev(int i)
    {
        if (i <= 0) return 0;
        // from the start of its line, or a stretch before it: clusters are only found going forward
        int at = Math.Max(LineStart(Math.Min(i, Text.Length)), i - 64);
        if (at >= i) return i - 1;
        if (at > 0 && char.IsLowSurrogate(Text[at])) at--;
        while (true) { int n = Next(at); if (n >= i) return at; at = n; }
    }
    static bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_';
    int WordLeft(int i) { while (i > 0 && !IsWord(Text[i - 1])) i--; while (i > 0 && IsWord(Text[i - 1])) i--; return i; }
    int WordRight(int i) { while (i < Text.Length && !IsWord(Text[i])) i++; while (i < Text.Length && IsWord(Text[i])) i++; return i; }
    int LineStart(int i) { while (i > 0 && Text[i - 1] != '\n') i--; return i; }
    int LineEnd(int i) { while (i < Text.Length && Text[i] != '\n') i++; return i; }

    /// <returns>true when handled.</returns>
    public bool Key(int vk, bool ctrl, bool shift, double now)
    {
        if (SpecialKey != null && SpecialKey(vk)) return true;
        void MoveTo(int p) { Caret = Math.Clamp(p, 0, Text.Length); if (!shift) Anchor = Caret; apart = true; }
        switch (vk)
        {
            case 0x25: // left
                if (HasSel && !shift) MoveTo(Sel.a); else MoveTo(ctrl ? WordLeft(Caret) : Prev(Caret)); return true;
            case 0x27: // right
                if (HasSel && !shift) MoveTo(Sel.b); else MoveTo(ctrl ? WordRight(Caret) : Next(Caret)); return true;
            case 0x24: MoveTo(ctrl || !Multiline ? 0 : LineStart(Caret)); return true;            // home
            case 0x23: MoveTo(ctrl || !Multiline ? Text.Length : LineEnd(Caret)); return true;    // end
            case 0x26: if (!Multiline) return false; { int ls = LineStart(Caret), col = Caret - ls; if (ls == 0) { MoveTo(0); return true; } int ps = LineStart(ls - 1); MoveTo(Math.Min(ps + col, ls - 1)); } return true;
            case 0x28: if (!Multiline) return false; { int ls = LineStart(Caret), col = Caret - ls, le = LineEnd(Caret); if (le >= Text.Length) { MoveTo(Text.Length); return true; } int ns = le + 1; MoveTo(Math.Min(ns + col, LineEnd(ns))); } return true;
            case 0x08: // backspace
                if (HasSel) Replace("", now);
                else if (Caret > 0) { Anchor = ctrl ? WordLeft(Caret) : Prev(Caret); Replace("", now); }
                return true;
            case 0x2E: // delete
                if (HasSel) Replace("", now);
                else if (Caret < Text.Length) { Anchor = ctrl ? WordRight(Caret) : Next(Caret); Replace("", now); }
                return true;
            case 0x0D: // enter
                if (Multiline && !ctrl) { Replace("\n", now); return true; }
                Submit?.Invoke(); return true;
            case 0x1B: Escape?.Invoke(); return true;
            case 0x41 when ctrl: Anchor = 0; Caret = Text.Length; apart = true; return true;                    // ctrl+A
            case 0x43 when ctrl: if (HasSel) Native.Win32.SetClipboardText(Text[Sel.a..Sel.b]); return true;
            case 0x58 when ctrl: if (HasSel) { Native.Win32.SetClipboardText(Text[Sel.a..Sel.b]); Replace("", now); } return true;
            case 0x56 when ctrl: { var s = Native.Win32.GetClipboardText(); apart = true; if (!string.IsNullOrEmpty(s)) Replace(s, now); } return true;
            case 0x5A when ctrl && shift:
            case 0x59 when ctrl: Back(redo, undo); return true;
            case 0x5A when ctrl: Back(undo, redo); return true;
        }
        return false;
    }

    /// <summary>Undo, or redo: the last state of one pile, with the one it replaces put on the other.</summary>
    void Back(Stack<(string, int)> from, Stack<(string, int)> to)
    {
        if (from.Count == 0) return;
        to.Push((Text, Caret));
        var (t, c) = from.Pop();
        Text = t; Caret = Anchor = Math.Min(c, t.Length); lastTypeTime = double.NegativeInfinity;
        Changed?.Invoke();
    }

    public void ClickAt(int index, bool shift) { Caret = Math.Clamp(index, 0, Text.Length); if (!shift) Anchor = Caret; }
    public void SelectTo(int index) { Caret = Math.Clamp(index, 0, Text.Length); }

    /// <summary>The word at <paramref name="index"/> selected (a double-click), or the gap between words.</summary>
    public void SelectWordAt(int index)
    {
        int i = Math.Clamp(index, 0, Text.Length);
        if (Text.Length == 0) { Anchor = Caret = 0; return; }
        // on the word's last letter's trailing edge: still that word
        if (i == Text.Length || (!IsWord(Text[i]) && i > 0 && IsWord(Text[i - 1]))) i--;
        bool word = IsWord(Text[i]);
        int a = i, b = i + 1;
        while (a > 0 && IsWord(Text[a - 1]) == word && Text[a - 1] != '\n') a--;
        while (b < Text.Length && IsWord(Text[b]) == word && Text[b] != '\n') b++;
        Anchor = a; Caret = b;
    }

    double lastPress = -10; int lastPressAt = -1; bool dragging, selectingWords;

    /// <summary>
    /// The mouse on the box, as a drag from the press: press places the caret (Shift extends the selection), moving
    /// selects, a second press soon on the same spot selects the word. <paramref name="final"/> is the release.
    /// </summary>
    public void Mouse(int index, bool final, bool shift, double now)
    {
        if (!dragging)
        {
            dragging = true;
            if (now - lastPress < 0.45 && Math.Abs(index - lastPressAt) <= 1 && !shift) { SelectWordAt(index); lastPress = -10; selectingWords = true; }
            else { ClickAt(index, shift); lastPress = now; lastPressAt = index; selectingWords = false; }
        }
        else if (!selectingWords) SelectTo(index);
        if (final) dragging = false;
    }

    /// <summary>Draws the field; returns the text layout's index hit test for clicks.</summary>
    /// <summary>A field's hint, exactly where <see cref="Draw"/> has it: for a box someone else's text is in for now. (Drawn as a label, it moved when the field was clicked.)</summary>
    public static void DrawHint(Canvas c, string hint, Box b, float size, float alpha = 1)
    {
        var fmt = c.Format(size, FontWeight.Normal, null, false, HAlign.Left, false, false);
        var layout = c.Layout(hint, fmt, 100000, 1000);
        c.ClipRect(b.Inset(-2, -2));
        c.DrawLayout(hint, fmt, layout, new Vector2(b.X + Clear, b.CY - layout.Metrics.Height / 2), Col.White.A(0.38f * alpha));
        c.Unclip();
    }

    public void Draw(Canvas c, Box b, float size, bool focused, double now, Color4 caretColor)
    {
        var fmt = c.Format(size, FontWeight.Normal, null, false, HAlign.Left, Multiline, false);
        bool empty = Text.Length == 0;
        var layout = c.Layout(empty ? Placeholder : Text, fmt, Multiline ? b.W : 100000, Multiline ? b.H : 1000);
        var m = layout.Metrics;
        float y = Multiline ? b.Y : b.CY - m.Height / 2;
        float scroll = 0;
        if (!empty && !Multiline)
        {
            var cp = layout.HitTestTextPosition((uint)Caret, false, out Vector2 pt);
            if (pt.X > b.W - 4) scroll = pt.X - b.W + 4;
        }
        c.ClipRect(b.Inset(-2, -2));
        if (!empty && HasSel)
        {
            var (a, bb) = Sel;
            for (int i = a; i < bb; i++)
            {
                var hm = layout.HitTestTextPosition((uint)i, false, out Vector2 p0);
                c.Fill(new Box(b.X + p0.X - scroll, y + hm.Top, Math.Max(2, hm.Width), hm.Height), caretColor.A(0.35f));
            }
        }
        bool dissolved = false;
        if (!empty) Dissolving = null;   // typed into again: an old clear is never replayed later
        // not on screen when it was cleared (drawn before, but not lately): nobody saw the words go, so there's no fade to play
        if (Dissolving != null && double.IsNaN(dissolveAt) && !double.IsNaN(shownBeforeClear) && now - shownBeforeClear > 0.25) Dissolving = null;
        lastDrawn = now;
        if (empty && Dissolving != null)
        {
            if (double.IsNaN(dissolveAt)) dissolveAt = now;
            double since = now - dissolveAt;
            var words = Dissolving.Replace('\n', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (since > (words.Length - 1) * DissolveWordGap + DissolveWordTime) Dissolving = null;
            else
            {
                c.LoaderFrame = c.Frame;   // keeps frames coming until the last word is gone
                // the placeholder fades back in as the words leave
                float back = (float)Math.Clamp(since / (DissolveWordTime + words.Length * DissolveWordGap), 0, 1);
                c.DrawLayout(Placeholder, fmt, layout, new Vector2(b.X + Clear, y), Col.White.A(0.38f * back));
                float x = b.X, space = c.Measure(" ", size, FontWeight.Normal).w;
                float lineH = m.Height;
                for (int i = 0; i < words.Length && x < b.Right; i++)
                {
                    float w = c.Measure(words[i], size, FontWeight.Normal).w, k = DissolveT(i, since);
                    var wb = new Box(x, y - 5 * k, w + 2, lineH);
                    string word = words[i];
                    if (k < 0.995f) c.Blurred(3 * k, () => c.Text(word, wb, size, Col.White, FontWeight.Normal, HAlign.Left, VAlign.Top), 1 - k);
                    x += w + space;
                }
                dissolved = true;
            }
        }
        if (!dissolved) c.DrawLayout(empty ? Placeholder : Text, fmt, layout, new Vector2(b.X - scroll + (empty ? Clear : 0), y), empty ? Col.White.A(0.38f) : Col.White);
        if (focused)
        {
            var hm = layout.HitTestTextPosition((uint)(empty ? 0 : Caret), false, out Vector2 cp);
            float blink = (float)(0.5 + 0.5 * Math.Cos((now - lastTypeTime) * Math.PI * 2 / 1.06));
            if (Steady || now - lastTypeTime < 0.5) blink = 1;
            c.Caret = new Box(b.X + cp.X - scroll, y + hm.Top, 1.6f, hm.Height).Through(c.Transform);
            c.Fill(new Box(b.X + cp.X - scroll, y + hm.Top + 1, 1.6f, Math.Max(size, hm.Height) - 2), caretColor.A(0.3f + 0.7f * blink), 0.8f);
        }
        c.Unclip();
        lastLayout = layout; lastOrigin = new Vector2(b.X - scroll, y);
    }

    Vortice.DirectWrite.IDWriteTextLayout lastLayout; Vector2 lastOrigin;
    public int IndexAt(float x, float y)
    {
        if (lastLayout == null || Text.Length == 0) return 0;
        var hm = lastLayout.HitTestPoint(x - lastOrigin.X, y - lastOrigin.Y, out var trailing, out _);
        return (int)hm.TextPosition + (trailing ? (int)hm.Length : 0);   // (an emoji is two: past half of one, what's typed there broke it)
    }
    public void Touch(double now) => lastTypeTime = now;
}
