using System.Globalization;
using Isola.App;
using Isola.Native;
using Isola.Render;
using Isola.Services;
using Vortice.Mathematics;
using Box = Isola.Render.Box;
using FontWeight = Vortice.DirectWrite.FontWeight;

namespace Isola.Island;

/// <summary>
/// Spotlight / Raycast for Windows. Type; ↑↓ move; Enter runs; → (or Tab)
/// shows the selected item's actions. Answers (math, conversions, colors, time,
/// commands, Home Assistant, notes, web) appear instantly; apps and files come
/// from Isola's index a moment later and are ranked in with them.
/// </summary>
public sealed class SearchPage : Page
{
    readonly TextBox box = new() { Placeholder = "Search apps, files, commands, or type math…", MaxLength = 260 };
    List<LItem> items = new();
    List<LItem> answers = new();
    List<SearchResult> files = new();
    int sel, actSel = -1;
    long debounce;
    Island isl;
    bool waiting;
    // the row chosen with the arrows, Tab or a right-click, by what it is: results landing late move the rows about,
    // and the choice stays on it instead of on whatever slid into its place
    string picked;
    static string KeyOf(LItem i) => i == null ? null : i.File != null ? "file|" + i.File.FullPath : i.Tag + "|" + i.Title;
    // Enter pressed before the apps and files were in (typed fast): done as soon as they are
    Action whenIn; long whenInTimer;
    LItem armed; double armedAt;     // destructive command waiting for a second Enter
    // the web's part: suggestions and an answer, a moment after typing stops
    List<string> webSuggest = new();
    WebAnswer webAnswer; WebIntent webFor;
    bool webPending;
    long webDebounce; CancellationTokenSource webCts;
    internal const float CardH = 108;
    static float RowH(LItem it) => it.Card != null ? CardH : 46;
    bool CardPending => webPending && webAnswer == null;
    internal IReadOnlyList<LItem> Items => items;
    internal string Query => box.Text;
    internal LItem SelectedForTest => items.ElementAtOrDefault(sel);
    /// <summary>Tests: another answer lands while the list is up.</summary>
    internal void AnswersForTest(LItem it) { answers.Add(it); Rebuild(); }
    // cut short by a call or a timer: what was typed, to carry on with
    string keptText; double keptAt;
    internal bool Resuming;
    internal const double KeepFor = 120;
    internal void Keep(double now) { keptText = box.Text; keptAt = now; }

    public SearchPage() { box.Changed = Schedule; }

    /// <summary>Type a query as if from the keyboard (the showcase uses it).</summary>
    internal void Type(string q) { box.Set(q); Schedule(); }

    public override string Key => "search";
    public override bool WantsKeyboard => true;
    public override double AmbientInterval(Island i) => waiting ? 1 / 30.0 : 0.5;   // skeleton shimmer, else caret blink

    public override void Shown(Island i)
    {
        isl = i;
        box.Set("", false);
        items.Clear(); answers.Clear(); files.Clear(); sel = 0; actSel = -1; armed = null; picked = null; whenIn = null; Ui.Cancel(ref whenInTimer);
        ClearWeb();
        box.Submit = () => Activate();
        i.Svc?.Search?.LauncherOpened();
        // fetch Home Assistant's entity list now, so devices are searchable by the time you've typed
        if (i.Svc?.Ha is { Configured: true } ha && ha.All.Count == 0 && !ha.Busy) _ = ha.RefreshAsync(true);
        box.Escape = () => isl.CloseToRest("search escape");
        box.Touch(i.Clock.Now);
        // back from a call or a timer: the search as it was (the caret at the end when it comes straight back,
        // all selected when opened again later, so typing starts a new one)
        if (keptText is { Length: > 0 } && i.Clock.Now - keptAt < KeepFor) { box.Set(keptText, !Resuming); Schedule(); }
        keptText = null; Resuming = false;
    }

    int Visible => Math.Min(items.Count - top, isl?.Cfg.SearchResults ?? 8);
    // first row shown: the list scrolls when it holds more than fit ("help" lists everything)
    int top;
    void KeepSelVisible() { int rows = isl?.Cfg.SearchResults ?? 8; if (sel < top) top = sel; else if (sel >= top + rows) top = sel - rows + 1; top = Math.Clamp(top, 0, Math.Max(0, items.Count - rows)); }

    public override (float, float, float) Size(Island i)
    {
        isl = i;
        bool unavailable = i.Svc?.Search?.Note != null;
        float listH = (waiting ? Math.Max(0, Math.Min(3, (isl?.Cfg.SearchResults ?? 8) - Visible)) * 46 : 0) + (CardPending ? CardH : 0);
        for (int k = 0; k < Visible; k++) listH += RowH(items[top + k]);
        bool empty = box.Text.Trim().Length == 0;
        if (empty) listH = 0;
        float actH = items.Count > 0 ? Actions().Count * 34 + 20 + PanelHead : 0;
        float h = 62 + (listH > 0 ? Math.Max(listH, actH) + 18 : 0) + (unavailable && listH > 0 ? 26 : 0);
        if (empty && i.Cfg.PinnedApps.Count > 0) h += PinnedH;
        return (680, Math.Min(h, 540), 30);
    }

    void Schedule()
    {
        Ui.Cancel(ref debounce);
        string q = box.Text;
        armed = null; picked = null; whenIn = null; Ui.Cancel(ref whenInTimer);
        answers = Launcher.Answers(q, isl);
        KeepWeb(q);
        Rebuild();
        if (q.Trim().Length == 0) { files.Clear(); waiting = false; ClearWeb(); Rebuild(); return; }
        // "10 km to mi", "12*4", "#ff8800", "time in tokyo" are questions, not file
        // names: searching the disk for them only adds noise under the answer
        if (answers.Any(x => x.Tag is "Calculator" or "Convert" or "Color" or "Time")) { files.Clear(); waiting = false; ClearWeb(); Rebuild(); return; }
        StartWeb(q);
        waiting = true;
        debounce = Ui.After(0.09, () => { debounce = 0; Run(q); });
    }

    /// <summary>
    /// Enter. Typed and pressed at once, the app meant isn't in the list yet: "chrome" and Enter searched Google for
    /// it. It waits the moment the results take (they're asked for right away), then runs the top one.
    /// </summary>
    void Enter(bool ctrl, bool shift)
    {
        var it = items.ElementAtOrDefault(sel);
        if (waiting && picked == null && actSel < 0 && it is not { Answer: true })
        {
            whenIn = () => Enter(ctrl, shift);
            Ui.Cancel(ref whenInTimer);
            whenInTimer = Ui.After(0.8, () => { whenInTimer = 0; waiting = false; Landed(); });   // never left hanging
            if (debounce != 0) { Ui.Cancel(ref debounce); Run(box.Text); }
            return;
        }
        if (it?.File != null && ctrl && shift) { Open(it.File, "runas"); return; }
        if (it?.File != null && ctrl) { Services.Shell.RevealInExplorer(it.File.FullPath); isl.CloseToRest("search reveal"); return; }
        Activate();
    }
    void Landed()
    {
        var go = whenIn; whenIn = null; Ui.Cancel(ref whenInTimer);
        if (go != null && isl?.Mode == Mode.Search) go();
    }

    // ---- the web: suggestions and answers --------------------------------

    void ClearWeb()
    {
        Ui.Cancel(ref webDebounce); webCts?.Cancel(); webCts = null;
        webSuggest = new(); webAnswer = null; webFor = null; webPending = false;
    }

    /// <summary>While typing: suggestions that still fit stay (no flicker on every key), an answer to another question goes.</summary>
    void KeepWeb(string q)
    {
        string t = q.Trim();
        webSuggest = webSuggest.Where(s => s.StartsWith(t, StringComparison.OrdinalIgnoreCase) && !string.Equals(s, t, StringComparison.OrdinalIgnoreCase)).ToList();
        if (webAnswer != null && !Equals(WebAnswers.Intent(q), webFor)) { webAnswer = null; webFor = null; }
    }

    void StartWeb(string q)
    {
        Ui.Cancel(ref webDebounce); webCts?.Cancel(); webCts = null;
        var web = isl?.Svc?.Web;
        // off, a path, or a web shortcut ("yt cats") already being the answer: nothing is sent
        if (web == null || isl?.Cfg.WebAnswers != true || !WebAnswers.Sendable(q) || answers.Any(x => x.Tag == "Web")) { webSuggest = new(); webAnswer = null; webPending = false; return; }
        webPending = WebAnswers.Intent(q) != null;
        webDebounce = Ui.After(0.15, () => Fetch(web, q));
    }

    async void Fetch(WebAnswers web, string q)
    {
        webDebounce = 0;
        var cts = new CancellationTokenSource(); webCts = cts;
        (List<string> s, WebAnswer a) r;
        try { r = await web.LookUp(q, cts.Token).ConfigureAwait(false); }
        catch (Exception ex) { Log.D("web", ex.Message); r = (new(), null); }
        Ui.Post(() =>
        {
            if (cts.IsCancellationRequested || q != box.Text) return;   // a newer query is on its way
            webSuggest = r.s ?? new(); webAnswer = r.a; webFor = WebAnswers.Intent(q); webPending = false;
            Log.D("web", $"{webSuggest.Count} suggestion(s){(webAnswer != null ? ", an answer from " + webAnswer.Source : "")}");
            Rebuild();
        });
    }

    static string Google(string q) => "https://www.google.com/search?q=" + Uri.EscapeDataString(q.Trim());

    LItem CardItem(WebAnswer a, string q)
    {
        var it = new LItem
        {
            Title = a.Title, Subtitle = a.Meta, Tag = a.Source, Card = a, Answer = true, Score = 1000,
            Icon = a.Kind switch { "define" => "\uE82D", "translate" => "\uF2B7", _ => "\uE774" },
        };
        it.Run = () => Win32.SetClipboardText(a.Copy);
        it.Actions.Add((a.Kind == "translate" ? "Copy translation" : "Copy", Glyph.Copy, "Enter", it.Run));
        it.Actions.Add(("Open in browser", Glyph.Globe, "", () => Services.Shell.Open(a.Url)));
        it.Actions.Add(("Search Google", Glyph.Search, "", () => Services.Shell.Open(Google(q))));
        return it;
    }

    LItem SuggestionItem(string s, int order)
    {
        bool answers = WebAnswers.Intent(s) != null;
        Action fill = () => { box.Set(s); Schedule(); };
        // one that's a question answers here, the rest search Google
        var it = new LItem { Title = s, Subtitle = answers ? "Answer it here" : "Search Google", Tag = "Suggestion", Icon = "\uE721", Score = -500 - order, KeepsOpen = answers };
        it.Run = answers ? fill : () => Services.Shell.Open(Google(s));
        it.Actions.Add((answers ? "Answer it here" : "Search Google", answers ? Glyph.Search : Glyph.Globe, "Enter", it.Run));
        if (answers) it.Actions.Add(("Search Google", Glyph.Globe, "", () => Services.Shell.Open(Google(s))));
        else it.Actions.Add(("Search for this here", Glyph.Search, "", fill));
        return it;
    }

    void Run(string q)
    {
        var s = isl?.Svc?.Search;
        if (s == null) { waiting = false; files.Clear(); Rebuild(); Landed(); return; }
        s.Query(q, 12, r =>
        {
            if (q != box.Text) return;          // a newer query is on its way
            waiting = false;
            files = r ?? new();
            Log.D("search", $"{Log.Private(q)} -> {files.Count} file result(s), {answers.Count} answer(s)");
            Rebuild();
            Landed();
        });
    }

    void Rebuild()
    {
        string q = box.Text.Trim();
        var all = new List<LItem>(answers);
        foreach (var f in files)
        {
            var ff = f;
            var it = new LItem
            {
                Title = f.Display, Subtitle = f.IsApp ? "Application" : f.Folder, Tag = f.IsApp ? "App" : f.IsFolder ? "Folder" : "File",
                IconPath = f.FullPath, File = f,
                // apps first, as in Raycast, when their name really matches; then files by rank
                Score = f.Score + (f.IsApp && f.Match >= SearchRank.Strong ? 120 : 0) - (f.IsFolder ? 15 : 0),
                Run = () => Open(ff, null),
            };
            FileActions(it);
            all.Add(it);
        }
        // Notepad, Calculator and other Windows apps are commands too, for PCs where they aren't in the Start menu
        all.RemoveAll(x => x.Tag == "Command" && all.Any(a => a.File?.IsApp == true && a.Title.Equals(x.Title, StringComparison.OrdinalIgnoreCase)));
        if (webAnswer != null) all.Add(CardItem(webAnswer, q));
        else if (q.Length > 0 && isl?.Svc?.Web != null && isl.Cfg.WebAnswers != true && WebAnswers.Intent(q) != null)
        {
            // a question, with web answers off: how to get the answer right here
            var on = new LItem { Title = "Answer this right here", Subtitle = "Turn on web answers in Settings -> Search & Keys", Tag = "Web", Icon = "\uE774", Score = -900 };
            on.Run = () => isl.OpenSettings("Search & Keys");
            on.Actions.Add(("Open Settings", Glyph.Settings, "Enter", on.Run));
            all.Add(on);
        }
        for (int k = 0; k < webSuggest.Count; k++) all.Add(SuggestionItem(webSuggest[k], k));
        if (q.Length > 0) all.Add(Launcher.WebFallback(q));
        if (Launcher.IsHelp(q) && isl != null)
        {
            items = Launcher.Help(isl, ex => { box.Set(ex); Schedule(); });
            sel = 0; top = 0; actSel = -1;
            isl.Retarget();
            return;
        }
        // answers pin to the top; everything else by score
        items = all.OrderByDescending(x => x.Answer).ThenByDescending(x => x.Score).ToList();
        top = 0;
        int keep = Math.Min(items.Count, isl?.Cfg.SearchResults ?? 8);
        if (items.Count > keep && !items.Take(keep).Any(x => x.Tag == "Web" && !x.Answer)) { var web = items.Last(); items = items.Take(keep - 1).Append(web).ToList(); }
        else items = items.Take(keep).ToList();
        int kept = picked == null ? -1 : items.FindIndex(x => KeyOf(x) == picked);
        if (kept >= 0) { sel = kept; actSel = Math.Min(actSel, items[kept].Actions.Count - 1); KeepSelVisible(); }
        else { sel = 0; actSel = -1; picked = null; }
        // the same rows, made anew: what was armed or just copied still is
        if (armed != null) { string k = KeyOf(armed); armed = items.FirstOrDefault(x => KeyOf(x) == k); }
        if (copied != null) { string k = KeyOf(copied); copied = items.FirstOrDefault(x => KeyOf(x) == k); }
        isl?.Retarget();
    }

    /// <summary>The actions a result offers (Tab), by name.</summary>
    internal List<(string Label, Action Run)> ActionsForTest(SearchResult r)
    {
        var it = new LItem { Title = r.Display, File = r, IconPath = r.FullPath };
        FileActions(it);
        return it.Actions.Select(x => (x.Item1, x.Item4)).ToList();
    }

    void FileActions(LItem it)
    {
        var r = it.File; string path = r.FullPath;
        it.Actions.Add(("Open", Glyph.OpenFile, "Enter", () => Open(r, null)));
        bool exe = r.IsApp || path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase);
        if (exe) it.Actions.Add(("Run as administrator", Glyph.Shield, "Ctrl+Shift+Enter", () => Open(r, "runas")));
        it.Actions.Add(("Open file location", Glyph.Folder, "Ctrl+Enter", () => { Services.Shell.RevealInExplorer(path); isl.CloseToRest("search reveal"); }));
        it.Actions.Add(("Copy path", Glyph.Copy, "", () => { Win32.SetClipboardText(path); isl.CloseToRest("search copy"); }));
        // a video, song, GIF or picture found by search can be converted from here: its likeliest format and Compress,
        // and the Convert tab for every other choice (a ZIP among them)
        var dl = isl?.Svc?.Downloads;
        if (dl != null && isl.Cfg.Downloads && !r.IsFolder && !exe && Services.Convertible.KindOf(path) != "other")
        {
            var opts = Services.Convertible.Options(Services.Convertible.KindOf(path), System.IO.Path.GetExtension(path));
            foreach (var o in opts.Where(o => o.Id != "zip").Take(1).Concat(opts.Where(o => o.Id == "small")))
            {
                string to = o.Id;
                it.Actions.Add((to == "small" ? "Compress" : $"Convert to {o.Label}", Glyph.Convert, "", () => { try { dl.Convert(path, to); isl.ShowConvert(); } catch (Exception ex) { App.Log.W("downloads", ex.Message); } }));
            }
            it.Actions.Add(("More formats", Glyph.Convert, "", () => isl.ShowConvert(new[] { path })));
        }
        it.Actions.Add(("Keep on shelf", Glyph.Pin, "", () => { isl.Svc?.Shelf?.Add(new[] { path }); isl.CloseToRest("kept"); }));
        if (exe)
        {
            it.Actions.Add(("Pin to Start", Glyph.Pin, "", () => { if (!Services.Shell.Verb(path, "pintostartscreen", 0)) More(r); else isl.CloseToRest("pin"); }));
            it.Actions.Add(("Pin to taskbar", Glyph.Pin, "", () => { if (!Services.Shell.Verb(path, "taskbarpin", 0)) More(r); else isl.CloseToRest("pin"); }));
        }
        if (exe && isl != null)
        {
            bool pinned = PinnedApps.Has(isl.Cfg, path);
            if (pinned || !PinnedApps.Full(isl.Cfg))
                it.Actions.Insert(1, (pinned ? "Unpin from the launcher" : "Pin to the launcher", pinned ? Glyph.Unpin : Glyph.Pin, "",
                    () => { PinnedApps.Toggle(isl.Cfg, r.Display, path); isl.SaveConfig(); box.Set(""); Schedule(); }));
        }
        if (r.IsApp) it.Actions.Add(("Uninstall", Glyph.Uninstall, "", () => { Services.Shell.Open("ms-settings:appsfeatures"); isl.CloseToRest("uninstall"); }));
        it.Actions.Add(("Properties", Glyph.More, "", () => { Services.Shell.Verb(path, "properties", 0); isl.CloseToRest("properties"); }));
        it.Actions.Add(("More options…", Glyph.More, "", () => More(r)));
    }

    List<(string label, char glyph, string hint, Action run)> Actions() => items.ElementAtOrDefault(sel)?.Actions ?? new();

    void More(SearchResult r)
    {
        Win32.GetCursorPos(out var pt);
        isl.ReleaseKeyboard();
        Services.Shell.ContextMenu(r.FullPath, Win32.GetForegroundWindow(), pt.X, pt.Y);
        isl.CloseToRest("context menu");
    }

    void Open(SearchResult r, string verb, bool typed = true)
    {
        Log.I("search", $"open {(verb ?? "")} {(r.IsApp ? "an app" : r.IsFolder ? "a folder" : "a file")}, {Log.Private(r.FullPath)}");
        isl.Svc?.Search?.Opened(typed ? box.Text : "", r);
        isl.CloseToRest("search open");
        Win32.AllowSetForegroundWindow(-1);   // let the launched app take the foreground from us
        // a Store app opens through shell:AppsFolder, with no working folder
        if (!Launch(r.FullPath, verb, r.IsFolder || r.Folder.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) ? null : r.Folder)) Log.W("search", "ShellExecute failed for " + Log.Private(r.FullPath));
    }

    /// <summary>Opens a file or app (path, verb, working folder); tests swap it so nothing is really started.</summary>
    internal static Func<string, string, string, bool> Launch = (path, verb, dir) => { Services.Shell.Open(path, null, verb, dir); return true; };

    /// <summary>Opens the n-th pinned app (from 0).</summary>
    void OpenPinned(int n)
    {
        var (title, path) = PinnedApps.Parse(isl.Cfg.PinnedApps.ElementAtOrDefault(n));
        if (path == null) return;
        Open(new SearchResult { Name = Path.GetFileName(path), Folder = Path.GetDirectoryName(path) ?? "", Title = title, IsApp = true }, null, typed: false);
    }

    void Activate()
    {
        var it = items.ElementAtOrDefault(sel);
        if (it == null) return;
        if (actSel >= 0) { var acts = it.Actions; if (actSel < acts.Count) { Run(it, acts[actSel].run); } return; }
        Run(it, it.Run);
    }

    void Run(LItem it, Action a)
    {
        if (a == null) return;
        if (it.Confirm && (armed != it || isl.Clock.Now - armedAt > 4)) { armed = it; armedAt = isl.Clock.Now; isl.Host.RequestFrame(); return; }
        Log.I("search", it.Tag == "Command" ? $"run '{it.Title}'" : $"run {it.Tag}");
        bool flashes = (it.Tag is "Calculator" or "Convert" or "Color" or "Time" || it.Card != null) && a == it.Run;
        bool staysOpen = flashes || (it.KeepsOpen && a == it.Run);
        Ui.Guard("launcher", a);
        if (it.File == null && !staysOpen && isl.Mode == Mode.Search) isl.CloseToRest("ran " + it.Tag);
        if (flashes) { copied = it; copiedAt = isl.Clock.Now; isl.Host.RequestFrame(); }
    }
    LItem copied; double copiedAt;

    public override bool OnKey(Island i, int vk, bool ctrl, bool shift)
    {
        // Ctrl+1 to Ctrl+6: the pinned apps, typed or not
        if (ctrl && !shift && vk >= 0x31 && vk < 0x31 + PinnedApps.Max && i.Cfg.PinnedApps.Count > vk - 0x31) { OpenPinned(vk - 0x31); return true; }
        int n = items.Count;
        switch (vk)
        {
            case 0x26: if (actSel >= 0) actSel = Math.Max(0, actSel - 1); else if (n > 0) { sel = (sel - 1 + n) % n; KeepSelVisible(); Pick(); } armed = null; return true;
            case 0x28: if (actSel >= 0) actSel = Math.Min(Actions().Count - 1, actSel + 1); else if (n > 0) { sel = (sel + 1) % n; KeepSelVisible(); Pick(); } armed = null; return true;
            case 0x09: if (n > 0) { actSel = actSel < 0 ? 0 : -1; Pick(); } return true;
            case 0x27 when box.Caret >= box.Text.Length && n > 0: if (actSel < 0) actSel = 0; Pick(); return true;
            case 0x25 when actSel >= 0: actSel = -1; return true;
            case 0x0D:
                Enter(ctrl, shift); return true;
        }
        return box.Key(vk, ctrl, shift, i.Clock.Now);
    }

    void Pick() => picked = KeyOf(items.ElementAtOrDefault(sel));

    public override bool OnChar(Island i, char ch) { box.Char(ch, i.Clock.Now); return true; }

    int haSeen;
    const float PinnedH = 92;

    /// <summary>
    /// The pinned apps under the bar, before anything is typed: icon and name, an unpin button on hover. They
    /// start at the left, sized so that six fill the row from edge to edge, and close up when one is unpinned.
    /// </summary>
    void Pinned(Canvas c, Ux ux, Box a, float t)
    {
        var pins = isl.Cfg.PinnedApps;
        if (pins.Count == 0) return;
        float y = a.Y + 62;
        c.Fill(new Box(a.X + 18, y - 4, a.W - 36, 1), Col.White.A(0.08f * t));
        const float gap = 8;
        float tw = (a.W - 36 - (PinnedApps.Max - 1) * gap) / PinnedApps.Max;
        for (int k = 0; k < pins.Count; k++)
        {
            var (title, path) = PinnedApps.Parse(pins[k]);
            // from the middle, so the window's own growing doesn't move it
            float off = ux.Anim("pinx:" + path, (k - (PinnedApps.Max - 1) / 2f) * (tw + gap), SpringSpec.Snappy);
            var tile = new Box(a.CX + off - tw / 2, y + 6, tw, 76);
            string id = "pin:" + k;
            float h = ux.HoverT(id), pr = ux.PressT(id);
            var tb = tile.Scale(1 - 0.03f * pr);
            c.Fill(tb, Col.White.A((0.04f + 0.06f * h) * t), 14);
            var ic = DashboardPage.AppIcon(c, path, 32);
            var ib = Box.Centered(tb.CX, tb.Y + 28, 32, 32);
            if (ic != null) c.Image(ic, c.OnPixels(ib), t); else c.Icon(Glyph.App, ib.CX, ib.CY, 20, Col.White.A(0.6f * t));
            c.Text(title, new Box(tb.X + 6, tb.Y + 50, tb.W - 12, 18), 11, Col.White.A(0.8f * t), FontWeight.Medium, HAlign.Center);
            int kk = k;
            ux.Add(id, tile, () => OpenPinned(kk), 14).Tooltip = $"{title} (Ctrl+{k + 1})";
            if (h > 0.05f || ux.TouchMode)
            {
                string p = path;
                ux.IconButton(id + ":unpin", tile.Right - 12, tile.Y + 12, 22, Glyph.Close, () => { PinnedApps.Toggle(isl.Cfg, title, p); isl.SaveConfig(); isl.Retarget(); }, null, 9, tooltip: "Unpin");
            }
        }
    }

    /// <summary>Where the typed text's room ends, and whether it leaves room for the hint beside it (tests).</summary>
    internal float FieldRight; internal bool HintFits;

    public override void Draw(Island i, Canvas c, Ux ux, Box a, float t)
    {
        isl = i;
        // Home Assistant's list arrived while this query was showing: ask again
        int haNow = i.Svc?.Ha?.All.Count ?? 0;
        if (haNow != haSeen) { haSeen = haNow; if (box.Text.Trim().Length >= 2) { answers = Launcher.Answers(box.Text, isl); Rebuild(); } }
        var accent = Paint.Accent(i);
        var bar = new Box(a.X + 18, a.Y + 10, a.W - 36, 42);
        c.Icon(Glyph.Search, bar.X + 14, bar.CY, 17, Col.White.A(0.85f * t));
        int queued = i.QueuedAlerts.Count(q => q.Priority < 2);
        string wq = queued == 1 ? "1 notification waiting" : $"{queued} notifications waiting";
        float ww = queued > 0 ? c.Measure(wq, 10.5f, FontWeight.SemiBold).w : 0;
        // what's typed stops before the note about waiting notifications, and the hint makes way for a long search (it
        // ran on under both)
        FieldRight = bar.Right - (queued > 0 ? ww + 34 : 74);
        box.Draw(c, new Box(bar.X + 36, bar.Y, FieldRight - bar.X - 36, bar.H), 17, true, i.Clock.Now, accent);
        HintFits = bar.X + 36 + c.Measure(box.Text, 17).w < bar.Right - 146;
        float hint = ux.Anim("search:hint", HintFits ? 1 : 0, SpringSpec.Content) * t;
        ux.Add("search:field", bar, () => i.TakeKeyboard(), 12, CursorKind.IBeam);
        var s = i.Svc?.Search;
        string note = s?.Note;
        // notices that came in while typing wait for the search to close: the bar says so
        if (queued > 0)
        {
            c.Text(wq, new Box(bar.Right - 8 - ww, bar.Y, ww + 2, bar.H), 10.5f, Col.White.A(0.5f * t), FontWeight.SemiBold);
            c.Icon(Glyph.Bell, bar.Right - 8 - ww - 11, bar.CY, 11, Col.White.A(0.5f * t));
        }
        else if (box.Text.Trim().Length == 0 && i.Cfg.PinnedApps.Count > 0)
            c.Text(i.Cfg.PinnedApps.Count == 1 ? "Ctrl+1 opens it" : $"Ctrl+1\u2013{i.Cfg.PinnedApps.Count} open them", new Box(bar.Right - 160, bar.Y, 152, bar.H), 10.5f, Col.White.A(0.3f * t), FontWeight.SemiBold, HAlign.Right);
        else if (!waiting) c.Text("↑↓ select · Tab actions", new Box(bar.Right - 130, bar.Y, 122, bar.H), 10.5f, Col.White.A(0.3f * hint), FontWeight.SemiBold, HAlign.Right);

        if (box.Text.Trim().Length == 0) { Pinned(c, ux, a, t); return; }
        float y = a.Y + 62;
        c.Fill(new Box(a.X + 18, y - 4, a.W - 36, 1), Col.White.A(0.08f * t));
        y += 6;
        if (note != null)
        {
            // the built-in index is in use: a quiet note, a spinner while it is still building
            if (s.Local.Building) Paint.Spinner(c, a.X + 30, y + 9, 12, Col.White.A(0.6f), i.Clock.Now, t);
            else c.Icon('', a.X + 30, y + 9, 12, Col.White.A(0.45f * t));   // info
            c.Text(note, new Box(a.X + 44, y, a.W - 80, 18), 11, Col.White.A(0.5f * t), FontWeight.Medium);
            y += 26;
        }
        var acts = Actions();
        float listW = a.W - 36 - 240;
        if (items.Count > (isl.Cfg.SearchResults))
        {
            // more than fit: the wheel scrolls, and a thin bar shows where you are
            float viewH = 0; for (int k = 0; k < Visible; k++) viewH += RowH(items[top + k]);
            var view = new Box(a.X + 14, y, listW, viewH);
            var srScroll = ux.Add("sr:scroll", view, null, 0, CursorKind.Arrow); srScroll.Notched = true; srScroll.ScrollPx = 80; srScroll.Wheel = (d, hz) => { top = Math.Clamp(top - Math.Sign(d) * 2, 0, Math.Max(0, items.Count - isl.Cfg.SearchResults)); sel = Math.Clamp(sel, top, top + isl.Cfg.SearchResults - 1); isl.Host.RequestFrame(); };
            float frac = (float)isl.Cfg.SearchResults / items.Count, pos = (float)top / Math.Max(1, items.Count - isl.Cfg.SearchResults);
            float barH = Math.Max(24, view.H * frac);
            c.Fill(new Box(view.Right + 4, view.Y + (view.H - barH) * pos, 3, barH), Col.White.A(0.25f * t), 1.5f);
        }
        // the answer on its way: a card-sized placeholder where it will land
        if (CardPending) { SkeletonCard(c, new Box(a.X + 14, y, listW, CardH - 4), i.Clock.Now, t); y += CardH; }
        float ry = y;
        for (int k = 0; k < Visible; k++)
        {
            var it = items[top + k];
            var row = new Box(a.X + 14, ry, listW, RowH(it) - 4);
            ry += RowH(it);
            bool on = top + k == sel;
            float selT = ux.Anim("sr:sel" + k, on ? 1 : 0, SpringSpec.Snappy);
            int kk = top + k;
            // a click opens it, as in the Start menu; its "..." (or a finger held on it) picks it, for its actions
            var rz = ux.Add("sr:" + k, row, () => { sel = kk; actSel = -1; Pick(); Activate(); }, 12);
            Action choose = rz.Hold = () => { if (kk >= items.Count) return; sel = kk; actSel = -1; armed = null; Pick(); isl.Host.RequestFrame(); };
            float h = ux.HoverT("sr:" + k);
            c.Fill(row, Col.Mix(Col.White.A(0.06f * h), accent.A(0.32f), selT).A(t), 12);
            if (it.Card != null) { DrawCard(c, it, row, on, t, i.Clock.Now); continue; }
            var ib = Box.Centered(row.X + 22, row.CY, 26, 26);
            if (it.Swatch is Color4 sw) { c.Fill(ib, sw.A(t), 7); c.Stroke(ib, Col.White.A(0.3f * t), 7); }
            else if (!string.IsNullOrEmpty(it.Icon))
            {
                // commands and answers: a Fluent icon on a soft tile, like an app icon's size
                c.Fill(ib, Col.White.A((on ? 0.16f : 0.09f) * t), 7);
                c.Icon(it.Icon[0], ib.CX, ib.CY, 14, Col.White.A(0.92f * t));
            }
            else
            {
                var ic = it.IconPath != null ? DashboardPage.AppIcon(c, it.IconPath, ib.W) : null;
                if (ic != null) c.Image(ic, c.OnPixels(ib), t);
                else c.Icon(it.File?.IsFolder == true ? Glyph.Folder : Glyph.File, ib.CX, ib.CY, 18, Col.White.A(0.7f * t));
            }
            bool flash = copied == it && i.Clock.Now - copiedAt < 1.2;
            bool armedNow = armed == it && i.Clock.Now - armedAt < 4;
            c.Text(armedNow ? $"Press Enter again to {it.Title.ToLowerInvariant()}" : it.Title, new Box(row.X + 44, row.Y + 3, row.W - 130, 20), it.Answer ? 15 : 13.5f,
                (armedNow ? Col.Hex(0xff9f0a) : Col.White).A(t), FontWeight.SemiBold);
            c.Text(flash ? "Copied to clipboard" : it.Subtitle, new Box(row.X + 44, row.Y + 21, row.W - 60, 18), 11, (flash ? Col.Hex(0x34c759) : Col.White).A((flash ? 0.9f : 0.5f) * t), FontWeight.Normal);
            // the pointer on another row: what else can be done with it, where its kind was
            bool more = h > 0.3f && !on && !ux.TouchMode;
            if (more) ux.IconButton("sr:" + k + ":more", row.Right - 21, row.CY, 26, Glyph.More, choose, null, 12, tooltip: "More actions");
            float tw = c.Measure(it.Tag, 10, FontWeight.SemiBold).w + 14;
            var tag = new Box(row.Right - tw - 10, row.Y + 5, tw, 17);
            if (!more) { c.Fill(tag, Col.White.A(0.08f * t), 8.5f); c.Text(it.Tag, tag, 10, Col.White.A(0.55f * t), FontWeight.SemiBold, HAlign.Center); }
            if (flash) isl.Host.RequestFrame();
        }
        // apps and files still on their way: placeholder rows where they will land
        if (waiting)
        {
            int extra = Math.Min(3, (isl.Cfg.SearchResults) - Visible);
            for (int k = 0; k < extra; k++)
                Paint.SkeletonRow(c, new Box(a.X + 14, ry + k * 46, listW, 42), i.Clock.Now, t * (1 - 0.22f * k), k + 1);
        }
        // actions for the selection
        if (acts.Count == 0) return;
        var panel = new Box(a.X + 14 + listW + 10, y, a.Right - 14 - (a.X + 14 + listW + 10), acts.Count * 34 + 14 + PanelHead);
        c.Fill(panel, Col.White.A(0.06f * t), 14);
        var cur = items.ElementAtOrDefault(sel);
        // Two results with the same buttons (two apps: Open, Run as administrator...) left the panel unchanged when the
        // arrows moved between them, as if it were stuck on the first. It names the result its buttons act on, and
        // its contents come in out of a slight blur as the selection moves, so the change shows.
        if (!ReferenceEquals(cur, panelFor)) { panelFor = cur; panelAt = i.Clock.Now; }
        float swap = PanelSwap(i.Clock.Now - panelAt);
        if (swap < 1) isl.Host.RequestFrame();
        float rise = (1 - swap) * 3;
        void Head() => c.Text(cur?.Title ?? "", new Box(panel.X + 14, panel.Y + 8 + rise, panel.W - 28, 18), 11, Col.White.A(0.5f * t * swap), FontWeight.SemiBold);
        if (swap < 1) c.Blurred((1 - swap) * 4, Head); else Head();
        for (int k = 0; k < acts.Count; k++)
        {
            var act = acts[k];
            var row = new Box(panel.X + 6, panel.Y + 7 + PanelHead + k * 34, panel.W - 12, 32);
            bool on = k == actSel;
            float h = ux.HoverT("sa:" + k);
            c.Fill(row, (on ? accent.A(0.4f) : Col.White.A(0.08f * h)).A(t), 9);
            var run = act.run;
            ux.Add("sa:" + k, row, () => Run(cur, run), 9);
            // the row's fill stays put (it's where the pointer is); what's on it settles in a beat after the name
            float fade = t * (0.35f + 0.65f * swap);
            float dy = rise;
            c.Icon(act.glyph, row.X + 15, row.CY + dy, 13, Col.White.A(0.85f * fade));
            c.Text(act.label, new Box(row.X + 32, row.Y + dy, row.W - 40, row.H), 12, Col.White.A(0.92f * fade), FontWeight.Medium);
            float lw = c.Measure(act.label, 12, FontWeight.Medium).w;
            float hw = string.IsNullOrEmpty(act.hint) ? 0 : c.Measure(act.hint, 9.5f, FontWeight.SemiBold).w;
            if (hw > 0 && 32 + lw + 12 + hw < row.W - 8) c.Text(act.hint, new Box(row.Right - hw - 10, row.Y + dy, hw + 2, row.H), 9.5f, Col.White.A(0.35f * fade), FontWeight.SemiBold, HAlign.Right);
        }
    }

    /// <summary>The line over the actions naming the result they act on.</summary>
    const float PanelHead = 24;
    LItem panelFor;
    double panelAt = double.NegativeInfinity;
    /// <summary>The actions' swap after the selection moves: 0 just moved, 1 settled (140 ms, eased out: arrow keys are pressed fast).</summary>
    internal static float PanelSwap(double since) { double p = Math.Clamp(since / 0.14, 0, 1); return (float)(1 - (1 - p) * (1 - p) * (1 - p)); }
    /// <summary>Tests: the result the action panel names, and how far its swap has got.</summary>
    internal (string name, float swap) PanelForTest(double now) => (panelFor?.Title, PanelSwap(now - panelAt));

    /// <summary>A definition, translation or summary: the answer large, what it is under it, then a few lines of it.</summary>
    /// <summary>
    /// The card while its answer is looked up, everything where DrawCard puts it: the tile, icon, title, the line
    /// under it and three of text. It was a list row stretched to the card's height (the icon halfway down, the lines
    /// at its top, no tile), which read as a hole with the results pushed under it.
    /// </summary>
    static void SkeletonCard(Canvas c, Box row, double now, float t)
    {
        c.Fill(row, Col.White.A(0.045f * t), 12);
        Paint.Skeleton(c, Box.Centered(row.X + 22, row.Y + 25, 26, 26), 7, now, t);
        float x = row.X + 44, w = row.W - 44 - 12;
        Paint.Skeleton(c, new Box(x, row.Y + 13, w * 0.38f, 12), 6, now, t);
        Paint.Skeleton(c, new Box(x, row.Y + 36, w * 0.54f, 8), 4, now, t * 0.8f);
        for (int k = 0; k < 3; k++) Paint.Skeleton(c, new Box(x, row.Y + 55 + k * 15, w * (k == 2 ? 0.72f : 0.97f), 8), 4, now, t * 0.6f);
    }

    void DrawCard(Canvas c, LItem it, Box row, bool on, float t, double now)
    {
        var a = it.Card;
        var ib = Box.Centered(row.X + 22, row.Y + 25, 26, 26);
        c.Fill(ib, Col.White.A((on ? 0.16f : 0.09f) * t), 7);
        c.Icon(it.Icon[0], ib.CX, ib.CY, 14, Col.White.A(0.92f * t));
        float x = row.X + 44, w = row.W - 44 - 12;
        float tw = c.Measure(it.Tag, 10, FontWeight.SemiBold).w + 14;
        var tag = new Box(row.Right - tw - 10, row.Y + 8, tw, 17);
        c.Fill(tag, Col.White.A(0.08f * t), 8.5f);
        c.Text(it.Tag, tag, 10, Col.White.A(0.55f * t), FontWeight.SemiBold, HAlign.Center);
        c.Text(a.Title, new Box(x, row.Y + 6, w - tw - 12, 26), a.Kind == "translate" ? 18 : 16, Col.White.A(t), FontWeight.SemiBold);
        bool flash = copied == it && now - copiedAt < 1.2;
        c.Text(flash ? "Copied to clipboard" : a.Meta, new Box(x, row.Y + 32, w, 16), 11, (flash ? Col.Hex(0x34c759) : Col.White).A((flash ? 0.9f : 0.5f) * t), FontWeight.Medium);
        c.Text(a.Body, new Box(x, row.Y + 51, w, row.H - 57), 11.5f, Col.White.A(0.78f * t), FontWeight.Normal, HAlign.Left, VAlign.Top, true);
        if (flash) isl.Host.RequestFrame();
    }

    static string Size(long b) => b < 1024 ? $"{b} B" : b < 1 << 20 ? $"{b / 1024.0:0} KB" : b < 1L << 30 ? $"{b / 1048576.0:0.#} MB" : $"{b / 1073741824.0:0.##} GB";

    // ---- calculator --------------------------------------------------------
    /// <summary>"= 12*(3+4)" or plain "12*(3+4)" → "= 84". Public for tests.</summary>
    public static string Calc(string q)
    {
        q = q.Trim().TrimStart('=').TrimEnd('=').Trim().Replace('×', '*').Replace('÷', '/').Replace('−', '-');
        q = System.Text.RegularExpressions.Regex.Replace(q, @"(?<=[\d)])(?<!\b0)\s*x\s*(?=[\d(.])", "*", System.Text.RegularExpressions.RegexOptions.IgnoreCase);   // 3x4
        // "15% of 80"
        var pm = System.Text.RegularExpressions.Regex.Match(q, @"^\s*([0-9.,]+)\s*%\s*of\s*(.+)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (pm.Success && double.TryParse(pm.Groups[1].Value.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out double pct))
        {
            string of = pm.Groups[2].Value.Trim();
            double? baseV = double.TryParse(of.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out double b0) ? b0
                : Calc(of) is { } r0 && double.TryParse(r0.TrimStart('=', ' ').Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out double b1) ? b1 : null;
            if (baseV is double bv) return "= " + Math.Round(pct / 100 * bv, 10).ToString("#,0.##########", CultureInfo.InvariantCulture);
        }
        if (q.Length < 3 || !q.Any(ch => "+-*/^%".Contains(ch)) || !q.Any(char.IsDigit)) return null;
        if (q.Any(ch => !"0123456789.+-*/^%() ,".Contains(ch))) return null;
        try
        {
            int p = 0;
            string s = Decimals(q.Replace(" ", ""));
            double v = Expr(s, ref p);
            if (p != s.Length || double.IsNaN(v) || double.IsInfinity(v)) return null;
            return "= " + (Math.Abs(v) >= 1e15 || (Math.Abs(v) < 1e-6 && v != 0) ? v.ToString("G10", CultureInfo.InvariantCulture) : Math.Round(v, 10).ToString("#,0.##########", CultureInfo.InvariantCulture));
        }
        catch { return null; }
    }
    // "1,250" is a thousand, "1,5" one and a half (as most of Europe writes it): the commas went, and 1,5+1 made 16
    static string Decimals(string s)
    {
        s = System.Text.RegularExpressions.Regex.Replace(s, @"(?<![\d.,])\d{1,3}(?:,\d{3})+(?![\d,])", m => m.Value.Replace(",", ""));
        return s.Replace(',', '.');
    }
    // + and - of a bare percent take it off what's before, as a calculator does: 200 - 15% is 170
    static double Expr(string s, ref int p)
    {
        double v = Term(s, ref p, out _);
        while (p < s.Length && (s[p] == '+' || s[p] == '-')) { char o = s[p++]; double r = Term(s, ref p, out bool pct); if (pct) r *= v; v = o == '+' ? v + r : v - r; }
        return v;
    }
    static double Term(string s, ref int p, out bool pct)
    {
        double v = Percent(s, ref p, out pct);
        while (p < s.Length && (s[p] == '*' || s[p] == '/' || s[p] == '%')) { char o = s[p++]; double r = Percent(s, ref p, out _); pct = false; v = o == '*' ? v * r : o == '/' ? v / r : v % r; }
        return v;
    }
    // a % with nothing to divide by after it is a percent; with a number after it, a remainder (17 % 5)
    static double Percent(string s, ref int p, out bool pct)
    {
        double v = Unary(s, ref p);
        pct = p < s.Length && s[p] == '%' && (p + 1 == s.Length || "+-*/)".Contains(s[p + 1]));
        if (pct) { p++; v /= 100; }
        return v;
    }
    // the power before the sign: -2^2 is -4
    static double Unary(string s, ref int p) { if (p < s.Length && s[p] == '-') { p++; return -Unary(s, ref p); } if (p < s.Length && s[p] == '+') { p++; return Unary(s, ref p); } return Pow(s, ref p); }
    static double Pow(string s, ref int p) { double v = Atom(s, ref p); if (p < s.Length && s[p] == '^') { p++; v = Math.Pow(v, Unary(s, ref p)); } return v; }
    static double Atom(string s, ref int p)
    {
        if (p < s.Length && s[p] == '(') { p++; double v = Expr(s, ref p); if (p >= s.Length || s[p] != ')') throw new FormatException(); p++; return v; }
        int st = p; while (p < s.Length && (char.IsDigit(s[p]) || s[p] == '.')) p++;
        if (st == p) throw new FormatException();
        return double.Parse(s[st..p], CultureInfo.InvariantCulture);
    }
}
