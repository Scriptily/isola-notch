using Isola.Render;
using Isola.Services;
using Isola.Island;
using Box = Isola.Render.Box;
using FontWeight = Vortice.DirectWrite.FontWeight;

namespace Isola.App;

/// <summary>Settings -> Notifications -> Apps: every app that has notified you, each with its switches (<see cref="NotificationApps"/>).</summary>
public sealed unsafe partial class SettingsWindow
{
    const float AppRowH = 48, AppGap = 3, AppCol = 84;
    /// <summary>So many apps show; with more, the list scrolls in the room these take, so the page isn't all apps.</summary>
    internal const int AppsShown = 10;
    // the list's own scroll, where it is on the page, and how far it goes (nothing to scroll: no box)
    float appsScroll, appsTarget, appsMax; Box appsView; string appsQuery = "";
    internal float AppsScrollForTest => appsScroll;
    internal Box AppsViewForTest => appsView;
    /// <summary>Whether the list has more that way (up is positive, as the wheel's).</summary>
    bool AppsGo(float up) => up > 0 ? appsTarget > 0.5f : appsTarget < appsMax - 0.5f;
    void AppsTo(float y) { appsTarget = Math.Clamp(y, 0, appsMax); dirty = true; }

    void AppsSection(Layout L)
    {
        L.Header("Apps");
        bool on = work.Notifications;
        // Announce's switches come in beside the others' once there's a voice to turn off
        float aloud = ux.Anim("apps:aloud", on && work.Announce ? 1 : 0, SpringSpec.Snappy);
        var tb = Field("appsearch", fields.TryGetValue("appsearch", out var f) ? f.Text : "");
        bool search = work.NotificationApps.Count > AppsShown;
        string query = search ? tb.Text.Trim() : "";
        using (When("apps", on))
        {
            var head = LabeledRow(L, "apps", "Apps that have notified you", "Off, nothing pops up. They wait in Windows' notification center", 2 * AppCol + 24, 52,
                find: "don't show these apps, mute, block, hide, silence an app, per app, Phone Link, iPhone, WhatsApp, Discord, Teams, read out");
            float labelY = head.Bottom - 26;
            canvas.Text("Show", new Box(ShowX(head, aloud) - 40, labelY, 80, 18), 11.5f, Col.White.A(0.55f), FontWeight.SemiBold, HAlign.Center);
            if (aloud > 0.02f) AnnounceAll(new Box(AnnounceX(head) - 40, labelY, 80, 18), aloud);

            if (search) AppSearch(L, tb);
            var list = AppsSorted(query);
            if (work.NotificationApps.Count == 0) Said(L, "No app has notified you yet");
            else if (list.Count == 0) Said(L, $"No app called \"{query}\"");

            AppRows(L, list, query, aloud);
            if (query.Length == 0)
            {
                foreach (var name in NotificationApps.TypedOnly(work)) TypedRow(L.Row(AppRowH), name, aloud);
                NewAppsRow(L.Row(AppRowH), aloud);
            }
        }
        L.End();
    }

    /// <summary>
    /// The rows: ten at most, then they scroll in their own box, on a page that scrolls too. The wheel and a finger move
    /// the list until it ends, and whichever of the two a scroll started on keeps it (<see cref="Ux.WheelAt"/>). Only the
    /// rows that show are drawn, however many there are.
    /// </summary>
    void AppRows(Layout L, List<NotificationApp> list, string query, float aloud)
    {
        const float step = AppRowH + AppGap;
        // in a short window, less: there's always some of the page around it to scroll by
        float full = list.Count * step, most = Math.Min(AppsShown * step, Math.Max(4 * step, pageH - 150));
        if (list.Count <= AppsShown) most = full;
        // (measured, or a row of the page shown in the search: only the room it takes)
        if (OffScreen || showOnly != null) { L.Y += most; return; }
        if (query != appsQuery) { appsQuery = query; appsTarget = 0; ux.Forget("apps:scroll"); }
        float h = ux.Anim("apps:h", most, SpringSpec.Content), top = L.Y;   // a search closes it up
        appsMax = Math.Max(0, full - most);
        if (touchKind != 5) appsTarget = Math.Clamp(appsTarget, 0, appsMax);
        float sc = appsScroll = ux.Anim("apps:scroll", appsTarget, SpringSpec.Scroll, 0.05);
        L.Y = top + h;
        if (h < AppGap + 1) return;
        var view = new Box(L.X, top, L.W, h - AppGap);
        bool scrolls = appsMax > 0;
        if (scrolls)
        {
            appsView = view;
            var z = ux.Add("apps:list", view, null, 0, CursorKind.Arrow);
            z.ScrollPx = 2 * step; z.Goes = AppsGo; z.Wheel = (d, _) => AppsTo(appsTarget - d / 120f * 2 * step);
            canvas.FadeScroll(view, sc, appsMax);
            canvas.MovingText = Math.Abs(sc - appsTarget) > 0.5f || touchKind == 5;
        }
        else canvas.ClipRect(view);
        appsFast = Math.Abs(sc - appsTarget) > 2 * step; appIconsNow = 0;
        int z0 = ux.ZoneCount, first = Math.Max(0, (int)(sc / step) - 1), last = Math.Min(list.Count - 1, (int)((sc + view.H) / step) + 1);
        // the one the keyboard is on is always there, or a scroll would take the focus from it
        int at = ux.Focused is { } on && (on.StartsWith("app:show:") || on.StartsWith("app:say:")) ? list.FindIndex(a => on.EndsWith(":" + a.Key, StringComparison.Ordinal)) : -1;
        void Row(int i) => AppRow(list[i], new Box(L.X, top - sc + i * step, L.W, AppRowH), aloud);
        if (at >= 0 && at < first) Row(at);
        for (int i = first; i <= last; i++) Row(i);
        if (at > last) Row(at);
        ux.SeenWithin(z0, view);
        if (!scrolls) { canvas.Unclip(); return; }
        canvas.Unfade();
        // over the rows, in the room right of their switches
        bool moving = canvas.MovingText;
        Paint.ScrollBar(canvas, ux, "apps", view, sc, appsTarget, view.H + appsMax, 1, AppsTo, "apps:scroll");
        canvas.MovingText = moving;
    }

    // sorted when something it's sorted by changed, not every frame
    List<NotificationApp> appsSorted = new(); int appsStamp; string appsFor;
    List<NotificationApp> AppsSorted(string query)
    {
        var h = new HashCode();
        foreach (var a in work.NotificationApps) { h.Add(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(a)); h.Add(a.Last); h.Add(a.Name); }
        int stamp = h.ToHashCode();
        if (appsFor != query || stamp != appsStamp) { appsSorted = NotificationApps.Sorted(work, query); appsStamp = stamp; appsFor = query; }
        return appsSorted;
    }

    static float AnnounceX(Box b) => b.Right - 40;
    static float ShowX(Box b, float aloud) => b.Right - 40 - AppCol * aloud;

    void Said(Layout L, string what) => canvas.Text(what, L.Row(AppRowH), 12.5f, Col.White.A(0.5f), FontWeight.Medium, HAlign.Center);

    /// <summary>The column's title turns the whole column off or on: to hear one app only, they'd all have to be turned off one by one.</summary>
    void AnnounceAll(Box b, float t)
    {
        bool any = work.NewAppsAnnounce || work.NotificationApps.Any(a => a.Announce);
        const string id = "apps:announce";
        var z = ux.Add(id, b.Inset(0, -7), () => { foreach (var a in work.NotificationApps) a.Announce = !any; work.NewAppsAnnounce = !any; Changed(); }, 8, CursorKind.Hand);
        z.Tooltip = any ? "Announce none of them" : "Announce all of them";
        canvas.Text("Announce", b, 11.5f, Col.White.A((0.55f + 0.4f * ux.HoverT(id)) * t), FontWeight.SemiBold, HAlign.Center);
    }

    void AppSearch(Layout L, TextBox tb)
    {
        var row = L.Row(52);
        var box = new Box(row.X + 10, row.Y + 9, row.W - 20, 34);
        bool focused = focusField == "appsearch";
        tb.Placeholder = "Search apps";
        tb.Escape = () => { tb.Set(""); focusField = null; dirty = true; };
        tb.Changed = () => dirty = true;
        canvas.Fill(box, Col.Black.A(focused ? 0.42f : 0.28f), 6);
        canvas.Stroke(box, focused ? Col.Hex(0x0a84ff) : Col.White.A(0.12f), 6, focused ? 1.5f : 1);
        canvas.Icon(Glyph.Search, box.X + 18, box.CY, 12, Col.White.A(0.5f));
        tb.Draw(canvas, new Box(box.X + 36, box.Y, box.W - 72, box.H), 13, focused, Ui.Clock.Now, Col.Hex(0x0a84ff));
        FieldZone("appsearch", tb, box, 6);
        if (tb.Text.Length > 0) ux.IconButton("appsearch:clear", box.Right - 18, box.CY, 22, Glyph.Close, () => { tb.Set(""); dirty = true; }, null, 9, tooltip: "Clear");
    }

    void AppRow(NotificationApp a, Box b, float aloud)
    {
        canvas.Fill(b, Col.White.A(0.055f), 8);
        float lit = 0.5f + 0.5f * ux.Anim("app:lit:" + a.Key, a.Show ? 1 : 0, SpringSpec.Snappy);
        AppPicture(a, Box.Centered(b.X + 34, b.CY, 28, 28), lit);
        string sub = a.Show && work.LiveNotificationApps.Contains(a.Key, StringComparer.OrdinalIgnoreCase) ? "Shown by Windows, where its buttons work" : a.Phone ? "Through Phone Link" : null;
        AppWords(b, a.Name, sub, lit, aloud);
        AppSwitches(b, a.Key, a.Show, v => NotificationApps.SetShow(work, a, v), a.Announce, v => a.Announce = v, aloud);
    }

    /// <summary>A name typed in the box there was before the list, for no app that has notified since: it still counts, and is turned back on here.</summary>
    void TypedRow(Box b, string name, float aloud)
    {
        Tile(Box.Centered(b.X + 34, b.CY, 28, 28), Glyph.Bell, 0.5f);
        bool phone = "Phone Link".Contains(name, StringComparison.OrdinalIgnoreCase);
        AppWords(b, name, phone ? "Every new app on your phone starts turned off" : "Turned off by name, not heard from since", 0.5f, aloud);
        ux.Switch("app:typed:" + name, ShowX(b, aloud) - 20, b.CY, false, () => { work.NotificationMutedApps.RemoveAll(m => m.Equals(name, StringComparison.OrdinalIgnoreCase)); Changed(); }, Col.Hex(0x0a84ff));
    }

    void NewAppsRow(Box b, float aloud)
    {
        Tile(Box.Centered(b.X + 34, b.CY, 28, 28), Glyph.Add, 1);
        AppWords(b, "New apps", "How an app starts when it joins the list", 1, aloud);
        AppSwitches(b, "new", work.NewAppsShow, v => work.NewAppsShow = v, work.NewAppsAnnounce, v => work.NewAppsAnnounce = v, aloud);
    }

    void AppWords(Box b, string name, string sub, float lit, float aloud)
    {
        float x = b.X + 60, w = ShowX(b, aloud) - 20 - 16 - x;
        if (sub == null) { canvas.Text(name, new Box(x, b.Y, w, b.H), 13.5f, Col.White.A(0.95f * lit), FontWeight.Medium); return; }
        canvas.Text(name, new Box(x, b.Y + 6, w, 19), 13.5f, Col.White.A(0.95f * lit), FontWeight.Medium);
        canvas.Text(sub, new Box(x, b.Y + 25, w, 16), 11, Col.White.A(0.5f * lit));
    }

    void AppSwitches(Box b, string key, bool show, Action<bool> setShow, bool announce, Action<bool> setAnnounce, float aloud)
    {
        ux.Switch("app:show:" + key, ShowX(b, aloud) - 20, b.CY, show, () => { setShow(!show); Changed(); }, Col.Hex(0x0a84ff));
        if (aloud < 0.02f) return;
        canvas.Push(null, aloud);
        // what isn't shown isn't read out either: its switch keeps its place, and waits
        using (When("app:say:" + key, show && work.Announce)) ux.Switch("app:say:" + key, AnnounceX(b) - 20, b.CY, announce, () => { setAnnounce(!announce); Changed(); }, Col.Hex(0x0a84ff));
        canvas.Pop();
    }

    void Tile(Box b, char glyph, float a)
    {
        canvas.Fill(b, Col.White.A(0.1f * a), 7);
        canvas.Icon(glyph, b.CX, b.CY, 13, Col.White.A(0.85f * a));
    }

    // ---- the apps' icons: fetched as their rows are first seen, off this thread ----
    internal Func<NotificationApp, byte[]> AppIconOf = NotificationApps.Icon;
    readonly Dictionary<string, byte[]> appIconData = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Vortice.Direct2D1.ID2D1Bitmap1> appIconBmps = new(StringComparer.OrdinalIgnoreCase);
    int appIconsGen = -1, appIconsNow; bool appsFast;
    Task appIconWork = Task.CompletedTask;

    void AppPicture(NotificationApp a, Box b, float lit)
    {
        if (a.Key == NotificationApps.Texts)
        {
            canvas.Fill(b, Col.Hex(0x34c759).A(lit), 7);
            canvas.Icon(Glyph.Message, b.CX, b.CY, 13, Col.White.A(lit));
            return;
        }
        var bmp = AppBitmap(a, b);
        float here = ux.Anim("app:icon:" + a.Key, bmp != null ? 1 : 0, SpringSpec.Content);
        if (here < 0.99f)
        {
            canvas.Fill(b, Col.White.A(0.1f * lit * (1 - here)), 7);
            canvas.Text(new System.Globalization.StringInfo(a.Name) is { LengthInTextElements: > 0 } s ? s.SubstringByTextElements(0, 1).ToUpper() : "", b, 13, Col.White.A(0.7f * lit * (1 - here)), FontWeight.SemiBold, HAlign.Center);
        }
        // a phone's icons are full squares, rounded by the phone; a PC app's have their own shape
        if (bmp != null) canvas.Image(bmp, b, lit * here, a.Phone ? 7 : 0, smooth: true);
    }

    Vortice.Direct2D1.ID2D1Bitmap1 AppBitmap(NotificationApp a, Box b)
    {
        if (appIconsGen != Gfx.Generation) { foreach (var x in appIconBmps.Values) x?.Dispose(); appIconBmps.Clear(); appIconsGen = Gfx.Generation; }
        if (appIconBmps.TryGetValue(a.Key, out var bmp)) return bmp;
        if (appIconData.TryGetValue(a.Key, out var data))
        {
            if (data == null) return null;
            if (++appIconsNow > 2) { dirty = true; return null; }   // a few came at once: over the next frames, or this one is late
            return appIconBmps[a.Key] = Canvas.Decode(canvas.C, data);
        }
        if (OffScreen || appsFast || b.Bottom < -200 || b.Y > pageH + 200) return null;   // not looked at yet, or flying past
        appIconData[a.Key] = null;   // asked for
        var of = new NotificationApp { Key = a.Key, Name = a.Name, Phone = a.Phone };
        appIconWork = appIconWork.ContinueWith(_ =>
        {
            byte[] got = null;
            try { got = AppIconOf(of); } catch (Exception ex) { Log.D("settings", "an app's icon: " + ex.Message); }
            if (got != null) Ui.Post(() => { appIconData[of.Key] = got; dirty = true; });
        }, TaskScheduler.Default);
        return null;
    }
}
