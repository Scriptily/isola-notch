using Isola.App;
using Isola.Render;
using Isola.Services;
using Vortice.Mathematics;
using Box = Isola.Render.Box;
using FontWeight = Vortice.DirectWrite.FontWeight;

namespace Isola.Island;

/// <summary>
/// The Convert tab: files come in (dropped on the island, chosen in Windows' dialog, pasted, or picked from the
/// Shelf), it tells what they are and offers only what they can become, the likeliest first and already picked,
/// with Compress and ZIP for anything. One button starts them all; their progress and results are listed under.
/// </summary>
public sealed partial class DashboardPage
{
    readonly List<string> staged = new();
    // the option picked; null for the likeliest (the first). One the files can't all make counts as unpicked
    // (Chosen), and comes back if they can again: a picture added and taken out leaves your GIF picked
    string convChoice;
    bool convShelf;      // choosing files from the shelf
    readonly HashSet<string> convShelfSel = new(StringComparer.OrdinalIgnoreCase);
    Box convDropZone; double convDropDrawn = double.NegativeInfinity;

    // Windows' dialog and the clipboard, replaceable in tests (they'd open a real dialog or read the real clipboard)
    internal static Func<nint, List<string>> ChooseFiles = owner => Native.FolderPicker.PickFiles(owner, "Choose files to convert", KnownFolders.Downloads);
    internal static Func<List<string>> ClipboardFiles = Native.Win32.GetClipboardFiles;
    internal static Func<byte[]> ClipboardPng = () => Native.Win32.GetClipboardPng();
    internal static Func<bool> ClipboardHasPicture = Native.Win32.ClipboardHasPicture;

    /// <summary>The copied picture, packed off the island's thread (one from an 8K screen takes seconds), then back on it; null when it can't be read, or is too big.</summary>
    static void CopiedPicture(Action<byte[]> then) => Task.Run(() =>
    {
        byte[] png = null;
        try { png = ClipboardPng(); } catch (Exception ex) { Log.W("clip", "the copied picture couldn't be read: " + ex.Message); }
        Ui.Post(() => then(png));
    });

    void PictureTooBig() => isl.Alert(new Alert { Key = "clip:big", Kind = "info", Title = "Couldn't read the picture", Subtitle = "It may be too big. Save it as a file and drop that here", Glyph = Glyph.Clipboard, Accent = Col.Gray(0.6f), Seconds = 3.5 });
    internal static Func<string> ClipboardText = Native.Win32.GetClipboardText;

    internal IReadOnlyList<string> StagedForTest => staged;
    internal string ConvChoiceForTest => Chosen()?.Id;

    /// <summary>Files (and folders) to convert, added to what's there: ones already in, or gone, are skipped.
    /// Returns how many came in.</summary>
    public int StageConvert(IEnumerable<string> paths)
    {
        int n = 0;
        foreach (var raw in paths ?? Enumerable.Empty<string>())
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string full;
            try { full = Path.GetFullPath(raw.Trim().Trim('"')); } catch { continue; }
            if (!File.Exists(full) && !Directory.Exists(full)) continue;
            FileFacts.Forget(full);
            if (staged.Contains(full, StringComparer.OrdinalIgnoreCase)) continue;
            staged.Add(full); n++;
        }
        if (n > 0)
        {
            convShelf = false;
            scroll["conv"] = 0;
            Log.I("convert", $"{n} file(s) to convert ({staged.Count} in all)");
        }
        return n;
    }

    ConvertOption Chosen()
    {
        var opts = Convertible.OptionsFor(staged);
        return opts.FirstOrDefault(o => o.Id == convChoice) ?? opts.FirstOrDefault();
    }

    /// <summary>Starts what's chosen on everything staged: one job a file, or one ZIP of them all.</summary>
    internal void RunConvert()
    {
        var dl = isl.Svc?.Downloads; var opt = Chosen();
        if (dl == null || opt == null || staged.Count == 0) return;
        try
        {
            if (opt.Id == "zip") dl.Zip(staged.ToList());
            else dl.Convert(staged.ToList(), opt.Id);
            Log.I("convert", $"{(opt.Id == "zip" ? "zipping" : "converting")} {staged.Count} file(s) to {opt.Id}");
            staged.Clear(); convChoice = null; scroll["convjobs"] = 0;
        }
        catch (Exception ex)
        {
            Log.W("convert", ex.Message);
            isl.Alert(new Alert { Key = "convert:bad", Kind = "info", Title = "Couldn't start it", Subtitle = ex.Message, Glyph = Glyph.Warning, Accent = Orange, Seconds = 5, Sound = Services.Sounds.Notice });
        }
        isl.Host.RequestFrame();
    }

    // ---- ways in ----------------------------------------------------------------------------------------------

    void ChooseToConvert()
    {
        var got = ChooseFiles(isl.Host.Window);
        // the dialog took the pointer away, and the island likely closed meanwhile: open it again on what was chosen
        if (got.Count > 0) isl.ShowConvert(got);
    }

    /// <summary>Copied files; a copied picture (a screenshot), saved first so it has a file to convert; or a path
    /// copied as text. An empty clipboard says what would work.</summary>
    void PasteToConvert()
    {
        var files = ClipboardFiles();
        if (files.Count > 0) { isl.ShowConvert(files); return; }
        if (ClipboardHasPicture())
        {
            CopiedPicture(png => { if (png == null) PictureTooBig(); else ConvertPicture(png); });
            return;
        }
        if (ClipboardText()?.Trim().Trim('"') is { Length: > 3 } path && (File.Exists(path) || Directory.Exists(path))) { isl.ShowConvert(new[] { path }); return; }
        isl.Alert(new Alert { Key = "convert:empty", Kind = "info", Title = "Nothing to convert", Subtitle = "Copy files in File Explorer, or a picture, then paste", Glyph = Glyph.Clipboard, Accent = Col.Gray(0.6f), Seconds = 2.6, Sound = Services.Sounds.Notice });
    }

    /// <summary>A copied picture with no file of its own: saved, so there's one to convert.</summary>
    void ConvertPicture(byte[] png) => Task.Run(() =>
    {
        try
        {
            string dir = Path.Combine(Path.GetTempPath(), "Isola", "pasted");
            Directory.CreateDirectory(dir);
            string f = Path.Combine(dir, $"Pasted picture {DateTime.Now:yyyy-MM-dd HHmmss}.png");
            WholeFile.Write(f, png);
            Ui.Post(() => isl.ShowConvert(new[] { f }));
        }
        catch (Exception ex) { Log.W("convert", "couldn't save the pasted picture: " + ex.Message); Ui.Post(() => isl.Alert(Isola.App.Alerts.NotKept(WholeFile.InWords(ex)))); }
    });

    /// <summary>What on the shelf can be converted or zipped: kept files and folders that are still there, and pictures.</summary>
    List<ShelfItem> ShelfFiles() => isl.Svc?.Shelf?.Items.Where(i => i.Kind is "file" or "image" && i.Exists).ToList() ?? new();

    /// <summary>Was the drop on the Shelf's "Convert" side? (Drawn there while files are dragged over it.)</summary>
    public bool ConvertDropAt(float x, float y) => isl.Clock.Now - convDropDrawn < 0.5 && convDropZone.Contains(x, y);

    // ---- drawing ----------------------------------------------------------------------------------------------

    void ConvertTab(Canvas c, Ux ux, Box p, float t)
    {
        var dl = isl.Svc?.Downloads;
        if (dl == null) return;
        staged.RemoveAll(f => !FileFacts.Of(f).Exists);
        if (convShelf) { ConvertFromShelf(c, ux, p, t); return; }
        if (staged.Count > 0) { Staging(c, ux, p, t); DropRing(c, ux, p, t); return; }
        var jobs = dl.Listed(conversions: true);
        float drop = ux.Anim("conv:drop", isl.DragHover ? 1 : 0, SpringSpec.Snappy);
        var accent = Paint.Accent(isl);
        if (jobs.Count == 0)
        {
            p = new Box(p.X, p.Y, p.W, p.H - spare);
            // nothing yet: the whole tab is the place to drop, with the other ways in under it
            var zone = new Box(p.X, p.Y, p.W, p.H - 48);
            c.Fill(zone, Col.White.A((0.035f + 0.03f * ux.HoverT("conv:zone")) * t), 16);
            if (drop > 0.01f) c.Fill(zone, accent.A(0.12f * drop * t), 16);
            c.Stroke(zone, (drop > 0.01f ? accent.A(0.75f * drop) : Col.White.A(0.1f)).A(t), 16, drop > 0.01f ? 1.6f : 1);
            float s = 1 + 0.08f * drop;
            c.Circle(zone.CX, zone.CY - 30, 24 * s, accent.A((0.16f + 0.1f * drop) * t));
            c.Icon(Glyph.Convert, zone.CX, zone.CY - 30, 19 * s, Col.White.A(0.92f * t));
            c.Text(isl.DragHover ? "Drop to convert" : "Drop files to convert", new Box(zone.X, zone.CY + 4, zone.W, 22), 14.5f, Col.White.A(0.9f * t), FontWeight.SemiBold, HAlign.Center);
            c.Text("Videos, songs, GIFs and pictures change format or get smaller. Any file can go in a ZIP.", new Box(zone.X + 40, zone.CY + 28, zone.W - 80, 36), 12, Col.White.A(0.5f * t), FontWeight.Normal, HAlign.Center, VAlign.Top, true);
            ux.Add("conv:zone", zone, ChooseToConvert, 16).Tooltip = "Choose files";
            WaysIn(c, ux, new Box(p.X, p.Bottom - 32, p.W, 32), true, t);
            return;
        }
        // conversions listed: a slim drop strip on top keeps the ways in one step away
        var strip = new Box(p.X, p.Y, p.W, 48);
        c.Fill(strip, Col.White.A(0.045f * t), 14);
        if (drop > 0.01f) c.Fill(strip, accent.A(0.14f * drop * t), 14);
        c.Stroke(strip, (drop > 0.01f ? accent.A(0.75f * drop) : Col.White.A(0.09f)).A(t), 14, drop > 0.01f ? 1.6f : 1);
        c.Circle(strip.X + 26, strip.CY, 15, accent.A(0.18f * t));
        c.Icon(Glyph.Convert, strip.X + 26, strip.CY, 13, Col.White.A(0.9f * t));
        float waysW = WaysIn(c, ux, new Box(strip.X, strip.Y + 10, strip.W - 10, 28), false, t);
        c.Text(isl.DragHover ? "Drop to convert" : "Drop files here", new Box(strip.X + 50, strip.Y, strip.W - 60 - waysW, strip.H), 12.5f, Col.White.A(0.88f * t), FontWeight.SemiBold);
        var rest = new Box(p.X, strip.Bottom + 14, p.W, p.Bottom - strip.Bottom - 14);
        int running = jobs.Count(j => j.Active);
        c.Text(running > 0 ? Going(jobs, "in progress") : jobs.Count == 1 ? "1 conversion" : $"{jobs.Count} conversions", new Box(rest.X + 2, rest.Y - 2, 200, 16), 11, Col.White.A(0.45f * t), FontWeight.SemiBold);
        ListButtons(ux, rest, jobs, "conv", "convert", "convjobs");
        JobList(c, ux, new Box(rest.X, rest.Y + 24, rest.W, rest.H - 24), jobs, "convjobs", t);
    }

    /// <summary>Choose files, Paste and From Shelf: centered under the drop zone, or along a strip's right end.
    /// Returns the width they took.</summary>
    float WaysIn(Canvas c, Ux ux, Box b, bool centered, float t)
    {
        float fs = centered ? 12.5f : 11.5f;
        var ways = new List<(string id, string label, char glyph, Action run)>
        {
            ("conv:choose", "Choose files", Glyph.OpenFile, ChooseToConvert),
            ("conv:paste", "Paste", Glyph.Clipboard, PasteToConvert),
        };
        if (ShelfFiles().Count > 0) ways.Add(("conv:shelf", "From Shelf", Glyph.Folder, () => { convShelf = true; convShelfSel.Clear(); scroll["convpick"] = 0; isl.Host.RequestFrame(); }));
        var widths = ways.Select(w => ux.PillWidth(w.label, true, fs)).ToList();
        float total = widths.Sum() + 8 * (ways.Count - 1);
        float x = centered ? b.CX - total / 2 : b.Right - total;
        for (int i = 0; i < ways.Count; i++)
        {
            ux.Pill(ways[i].id, new Box(x, b.Y, widths[i], b.H), ways[i].label, ways[i].run, Col.White, ways[i].glyph, false, fs);
            x += widths[i] + 8;
        }
        return total;
    }

    /// <summary>An accent ring around the tab while files are dragged over it.</summary>
    void DropRing(Canvas c, Ux ux, Box p, float t)
    {
        float drop = ux.Anim("conv:drop", isl.DragHover ? 1 : 0, SpringSpec.Snappy);
        if (drop <= 0.01f) return;
        c.Fill(p.Inset(-6), Paint.Accent(isl).A(0.1f * drop * t), 18);
        c.Stroke(p.Inset(-6), Paint.Accent(isl).A(0.7f * drop * t), 18, 1.6f);
    }

    /// <summary>Rows the staged list shows before it scrolls, and each row's room.</summary>
    const int StagedRows = 3; const float StagedRowH = 40;

    void Staging(Canvas c, Ux ux, Box p, float t)
    {
        // what's here, in a line: "3 videos · 48.2 MB"
        var kinds = staged.Select(f => FileFacts.Of(f).Folder ? "other" : Convertible.KindOf(f)).Distinct().ToList();
        long bytes = staged.Sum(f => Math.Max(0, FileFacts.Of(f).Size));
        string what = kinds.Count == 1 ? $"{staged.Count} {Convertible.Noun(kinds[0], staged.Count).ToLowerInvariant()}" : $"{staged.Count} files";
        if (staged.Count == 1) what = Convertible.Noun(kinds[0]);
        c.Text(bytes > 0 ? $"{what} · {Size(bytes)}" : what, new Box(p.X + 2, p.Y - 2, p.W - 160, 18), 11, Col.White.A(0.5f * t), FontWeight.SemiBold);
        // more, from anywhere, and start over
        float bx = p.Right - 12;
        ux.IconButton("conv:restart", bx, p.Y + 7, 26, Glyph.Close, () => { ux.Dust.Blow(k => k.StartsWith("conv:f:")); staged.Clear(); convChoice = null; isl.Host.RequestFrame(); }, null, 10, tooltip: "Start over");
        bx -= ux.Apart(30);
        float ax = bx;
        ux.IconButton("conv:more", ax, p.Y + 7, 26, Glyph.Add, () =>
        {
            var m = new List<MenuItem> { new("Choose files", Glyph.OpenFile, ChooseToConvert), new("Paste files", Glyph.Clipboard, PasteToConvert) };
            if (ShelfFiles().Count > 0) m.Add(new("From the shelf", Glyph.Folder, () => { convShelf = true; convShelfSel.Clear(); scroll["convpick"] = 0; }));
            isl.OpenMenu("conv:more", Box.Centered(ax, p.Y + 7, 26, 26), m);
        }, isl.MenuFor == "conv:more" ? Col.White : null, 11, tooltip: isl.MenuFor == "conv:more" ? null : "Add files");

        // the files, a row each
        int rows = Math.Min(StagedRows, staged.Count);
        var list = new Box(p.X, p.Y + 26, p.W, rows * StagedRowH - 4 + spare);
        float content = staged.Count * StagedRowH - 4;
        float sc = Scrolled(ux, "conv", content, list.H);
        if (staged.Count > rows)
        {
            var cs = ux.Add("conv:scroll", list, null, 0, CursorKind.Arrow); cs.ScrollPx = StagedRowH;
            cs.Wheel = (d, h) => { scroll["conv"] = Math.Clamp(scroll.GetValueOrDefault("conv") - d / 120f * StagedRowH, 0, Math.Max(0, content - list.H)); isl.Host.RequestFrame(); };
            Bar(c, ux, "conv", list, sc, content, t);
            list = new Box(list.X, list.Y, list.W - Paint.ScrollLane, list.H);
        }
        // (cut as rows close up too: the last one, coming up from below, would pass over the choices under the list)
        bool cut = staged.Count > rows || ux.Dust.Alive;
        if (cut) c.FadeScroll(list, sc, content - list.H);
        for (int i = 0; i < staged.Count; i++)
        {
            float at = i * StagedRowH;
            var row = new Box(list.X, list.Y + at + ux.Dust.Under("staged", at) - (staged.Count > rows ? sc : 0), list.W, StagedRowH - 4);
            if (row.Bottom < list.Y || row.Y > list.Bottom) continue;
            string f = staged[i], id = "conv:f:" + f;
            ux.Dust.Row(id, row, list, () =>
            {
            var z = ux.Add(id, row, () => { }, 10, CursorKind.Arrow);
            z.Tooltip = f; z.Keyed = true;
            float h = ux.HoverT(id);
            float appear = ux.AnimFrom(id + ":in", 0, 1, SpringSpec.Content);
            if (appear < 0.999f) c.Push(null, appear);
            c.Fill(row, Col.White.A((0.05f + 0.04f * h) * t), 10);
            Thumb(c, f, Box.Centered(row.X + 22, row.CY, 26, 26), t);
            float right = row.Right - (h > 0.3f || ux.TouchMode ? 36 : 10);
            c.Text(Path.GetFileName(f), new Box(row.X + 44, row.Y + 3, right - row.X - 48, 17), 12.5f, Col.White.A(0.92f * t), FontWeight.SemiBold);
            c.Text(FileLine(f), new Box(row.X + 44, row.Y + 19, right - row.X - 48, 15), 11, Col.White.A(0.5f * t), FontWeight.Medium);
            if (appear < 0.999f) c.Pop();
            if (h > 0.3f || ux.TouchMode)
            {
                string ff = f;
                ux.IconButton(id + ":x", row.Right - 18, row.CY, 22, Glyph.Close, () => { ux.Dust.Blow(id); staged.Remove(ff); }, null, 9, tooltip: "Remove");
            }
            }, "staged", at, StagedRowH);
        }
        if (cut) c.Unfade();

        // what they can become: the likeliest first and picked; one row of chips
        var opts = Convertible.OptionsFor(staged);
        var chosen = Chosen();
        float cy = list.Bottom + 14, x = p.X;
        foreach (var o in opts)
        {
            float w = ux.PillWidth(o.Label, false, 12);
            if (x + w > p.Right) break;
            string oid = o.Id;
            ux.Pill("conv:to:" + o.Id, new Box(x, cy, w, 30), o.Label, () => { convChoice = oid; isl.Host.RequestFrame(); }, Col.White, '\0', o.Id == chosen?.Id, 12);
            x += w + 6;
        }

        // and go: what it does in a line, and the button that does it
        float by = cy + 30 + 14;
        string verb = chosen?.Id switch
        {
            "zip" => staged.Count == 1 ? "Zip it" : $"Zip {staged.Count} files",
            "small" => staged.Count == 1 ? "Compress" : $"Compress {staged.Count} files",
            _ => staged.Count == 1 ? $"Convert to {chosen?.Label}" : $"Convert {staged.Count} files",
        };
        float gw = ux.PillWidth(verb, true, 13) + 8;
        var go = new Box(p.Right - gw, by, gw, 34);
        Primary(c, ux, "conv:go", go, verb, chosen?.Id == "zip" ? Glyph.Folder : Glyph.Convert, RunConvert, t);
        string where = isl.Cfg.DownloadTo == "shelf" ? "kept on the shelf" : isl.Cfg.DownloadTo == "folder" && isl.Cfg.DownloadFolder.Length > 0 ? "saved to " + Path.GetFileName(isl.Cfg.DownloadFolder) : "saved to Downloads";
        // the first time, FFmpeg is fetched before anything converts: worth saying in place of where it goes
        if (chosen != null && staged.Any(f => !Convertible.InProcess(chosen.Id, Convertible.KindOf(f))) && isl.Svc?.Tools is { Ready: false }) where = "fetches FFmpeg first";
        c.Text($"{chosen?.Hint}{(string.IsNullOrEmpty(chosen?.Hint) ? "" : " · ")}{where}", new Box(p.X + 2, by, go.X - p.X - 12, 34), 11.5f, Col.White.A(0.55f * t), FontWeight.Medium);
    }

    /// <summary>A filled button for the one thing a view is for: it shrinks a touch while held.</summary>
    void Primary(Canvas c, Ux ux, string id, Box b, string label, char glyph, Action run, float t, bool enabled = true)
    {
        if (enabled) ux.Add(id, b, run, b.H / 2);
        float h = ux.HoverT(id), pr = ux.PressT(id);
        var bb = b.Scale(1 - 0.03f * pr);
        c.Fill(bb, (enabled ? Blue : Col.White.A(0.12f)).A((enabled ? 0.92f + 0.08f * h : 1) * t), bb.H / 2);
        float tw = c.Measure(label, 13, FontWeight.SemiBold).w;
        float gx = bb.CX - (Ux.PillIcon + tw) / 2;
        var fg = Col.White.A((enabled ? 1 : 0.4f) * t);
        c.Icon(glyph, gx + 7, bb.CY, 13, fg);
        c.Text(label, new Box(gx + Ux.PillIcon, bb.Y, tw + 4, bb.H), 13, fg, FontWeight.SemiBold);
    }

    /// <summary>A file's picture (a picture's own, small), its app's icon, or a glyph for its kind.</summary>
    void Thumb(Canvas c, string path, Box b, float t)
    {
        string kind = FileFacts.Of(path).Folder ? "folder" : Convertible.KindOf(path);
        if (kind == "image" || kind == "gif")
        {
            var img = Paint.Small(c, path);
            if (img != null) { c.Image(img, b, t, 6, smooth: true); return; }
        }
        var ic = kind == "folder" ? null : AppIcon(c, path, b.W - 2);
        if (ic != null) { c.Image(ic, c.OnPixels(b.Inset(1)), t); return; }
        c.Fill(b, Col.White.A(0.08f * t), 6);
        c.Icon(kind switch { "folder" => Glyph.Folder, "video" => Glyph.Video, "audio" => Glyph.Music, "image" or "gif" => '', _ => Glyph.File }, b.CX, b.CY, 13, Col.White.A(0.75f * t));
    }

    /// <summary>"MP4 video · 24.1 MB", "Folder · 12 files".</summary>
    static string FileLine(string path)
    {
        var f = FileFacts.Of(path);
        if (!f.Exists) return "Moved or deleted";
        if (f.Folder) return f.Count < 0 ? "Folder" : f.Count == 1 ? "Folder · 1 file" : f.Count >= FileFacts.MaxCount ? "Folder · 1,000+ files" : $"Folder · {f.Count} files";
        string kind = KindOf(Path.GetExtension(path).TrimStart('.').ToUpperInvariant());
        return f.Size < 0 ? kind : $"{kind} · {Size(f.Size)}";
    }

    /// <summary>Picking from the shelf: what's there that can be converted, ticked to add.</summary>
    void ConvertFromShelf(Canvas c, Ux ux, Box p, float t)
    {
        var items = ShelfFiles();
        convShelfSel.RemoveWhere(s => !items.Any(i => string.Equals(i.Path, s, StringComparison.OrdinalIgnoreCase)));
        c.Text("From your shelf", new Box(p.X + 2, p.Y - 3, 200, 18), 12.5f, Col.White.A(0.9f * t), FontWeight.SemiBold);
        if (items.Count > 1)
        {
            bool all = convShelfSel.Count == items.Count;
            ux.Pill("conv:pick-all", new Box(p.Right - 90 - 8 - 84, p.Y - 5, 84, 24), all ? "Select none" : "Select all", () =>
            {
                if (all) convShelfSel.Clear(); else foreach (var i in items) convShelfSel.Add(i.Path);
            }, Col.White, '\0', false, 11);
        }
        ux.Pill("conv:pick-cancel", new Box(p.Right - 90, p.Y - 5, 90, 24), "Back", () => { convShelf = false; isl.Host.RequestFrame(); }, Col.White, '\0', false, 11);
        var list = new Box(p.X, p.Y + 26, p.W, p.H - 26 - 48);   // the tab is as tall as four rows and the button
        PickList(c, ux, list, "convpick", items.Select(i => (i.Path, i.Kind == "image" ? "Picture" : i.Name, FileLine(i.Path), (bool?)convShelfSel.Contains(i.Path))).ToList(),
            path => { if (!convShelfSel.Remove(path)) convShelfSel.Add(path); isl.Host.RequestFrame(); }, t);
        int n = convShelfSel.Count;
        string label = n == 0 ? "Add" : n == 1 ? "Add 1 file" : $"Add {n} files";
        float gw = ux.PillWidth(label, true, 13) + 8;
        Primary(c, ux, "conv:pick-add", new Box(p.Right - gw, p.Bottom - 34, gw, 34), label, Glyph.Add, () =>
        {
            var chosen = items.Where(i => convShelfSel.Contains(i.Path)).Select(i => i.Path).ToList();
            convShelf = false; convShelfSel.Clear();
            StageConvert(chosen);
            isl.Host.RequestFrame();
        }, t, n > 0);
        c.Text(n == 0 ? "Tick what to convert" : "", new Box(p.X + 2, p.Bottom - 34, p.W - gw - 12, 34), 11.5f, Col.White.A(0.5f * t), FontWeight.Medium);
    }

    /// <summary>
    /// A list to pick from: each row its thumbnail, name and a line on what it is; with a tick when
    /// <c>selected</c> is set (several can be picked), without one when a click picks it outright.
    /// </summary>
    void PickList(Canvas c, Ux ux, Box list, string key, List<(string path, string title, string line, bool? selected)> rows, Action<string> click, float t, Func<string, char> glyph = null)
    {
        const float rh = 44;
        float content = rows.Count * rh - 4;
        float sc = Scrolled(ux, key, content, list.H);
        bool scrolls = Paint.Scrolls(content, list.H);
        if (scrolls)
        {
            ux.Add(key + ":scroll", list, null, 0, CursorKind.Arrow).Wheel = (d, h) => { scroll[key] = Math.Clamp(scroll.GetValueOrDefault(key) - d / 120f * rh, 0, Math.Max(0, content - list.H)); isl.Host.RequestFrame(); };
            Bar(c, ux, key, list, sc, content, t);
            list = new Box(list.X, list.Y, list.W - Paint.ScrollLane, list.H);
        }
        else sc = 0;
        c.FadeScroll(list, sc, content - list.H);
        for (int i = 0; i < rows.Count; i++)
        {
            var (path, title, line, sel) = rows[i];
            var row = new Box(list.X, list.Y + i * rh - sc, list.W, rh - 4);
            if (row.Bottom < list.Y || row.Y > list.Bottom) continue;
            string id = key + ":" + path;
            string pp = path;
            ux.Add(id, row, () => click(pp), 10);
            float h = ux.HoverT(id), pr = ux.PressT(id);
            var rb = row.Scale(1 - 0.01f * pr);
            bool on = sel == true;
            c.Fill(rb, (on ? Paint.Accent(isl).A(0.16f) : Col.White.A(0.05f + 0.05f * h)).A(t), 10);
            if (glyph != null)
            {
                c.Fill(Box.Centered(rb.X + 22, rb.CY, 28, 28), Col.White.A(0.08f * t), 7);
                c.Icon(glyph(path), rb.X + 22, rb.CY, 13, Col.White.A(0.8f * t));
            }
            else Thumb(c, path, Box.Centered(rb.X + 22, rb.CY, 28, 28), t);
            float right = rb.Right - (sel.HasValue ? 44 : 12);
            c.Text(title, new Box(rb.X + 46, rb.Y + 4, right - rb.X - 46, 17), 12.5f, Col.White.A(0.92f * t), FontWeight.SemiBold);
            c.Text(line, new Box(rb.X + 46, rb.Y + 21, right - rb.X - 46, 15), 11, Col.White.A(0.5f * t), FontWeight.Medium);
            if (sel.HasValue)
            {
                // the box fills, then the check draws itself; cleared, it unwinds quickly
                float k = ux.Anim(id + ":tick", on ? 1 : 0, on ? SpringSpec.Snappy : new SpringSpec(0.12, 1));
                float cx = rb.Right - 22, cyy = rb.CY;
                c.Ring(cx, cyy, 9, Col.White.A(0.35f * (1 - k) * t), 1.4f);
                if (k > 0.01f)
                {
                    c.Circle(cx, cyy, 9.5f * Math.Min(1, k * 1.6f), Paint.Accent(isl).A(t));
                    c.DrawnCheck(cx, cyy, 12, (k - 0.3f) / 0.7f, Col.InkOn(Paint.Accent(isl)).A(t), 1.8f);
                }
            }
        }
        c.Unfade();
    }
}
