using Isola.App;
using Isola.Render;
using Isola.Services;
using Vortice.Mathematics;
using Box = Isola.Render.Box;
using FontWeight = Vortice.DirectWrite.FontWeight;

namespace Isola.Island;

/// <summary>
/// The Downloads tab: a link bar on top (paste, choose video or audio, press Enter) and every download under it,
/// running ones first, with what each did. Conversions have their own list on the Convert tab.
/// </summary>
public sealed partial class DashboardPage
{
    readonly TextBox linkBox = new() { Placeholder = "Paste a link to download a video or its audio", MaxLength = 20000 };
    bool linkFocused, linkAudio;
    internal string LinkTextForTest => linkBox.Text;
    double linkBadAt = -10; string linkBad = "";

    static readonly Color4 Green = Col.Hex(0x34c759), Orange = Col.Hex(0xff9f0a), Blue = Col.Hex(0x0a84ff);

    /// <summary>Recordings: the link goes into the bar a few characters at a time, then it starts.</summary>
    internal void ShowcaseLink(string link, bool audio)
    {
        linkFocused = true; linkAudio = audio; linkBox.Set("");
        isl.Host.RequestFrame();
        int step = Math.Max(1, link.Length / 14);
        for (int i = step, k = 1; i < link.Length + step; i += step, k++)
        {
            string part = link[..Math.Min(i, link.Length)];
            Ui.After(k * 0.05, () => { linkBox.Set(part); isl.Host.RequestFrame(); });
        }
        Ui.After((link.Length / step + 2) * 0.05 + 0.6, StartLink);
    }

    /// <summary>A link dropped on the Downloads tab is there to be downloaded: it starts, as the video or the audio, whichever the bar is on.</summary>
    public void LinkDropped(string text) => StartLinks(text);

    void InitDownloads()
    {
        linkBox.Submit = StartLink;
        linkBox.Escape = () => { linkFocused = false; isl.DoneTyping(); };
    }

    void StartLink()
    {
        var dl = isl.Svc?.Downloads;
        if (dl == null || linkBox.Text.Trim().Length == 0) return;
        // the caret stays, for the next link
        if (StartLinks(linkBox.Text)) { linkBox.Set(""); sentFrom = linkBox; }
    }

    /// <summary>Starts every link in what was pasted or dropped: one, or a whole list of them.</summary>
    bool StartLinks(string text)
    {
        var dl = isl.Svc?.Downloads;
        var links = Downloads.Links(text);
        if (dl == null) return false;
        if (links.Count == 0) { Bad("That isn't a web link"); return false; }
        try { dl.Download(links, linkAudio); scroll["dl"] = 0; isl.Host.RequestFrame(); return true; }
        catch (Exception ex) { Bad(ex.Message); return false; }
    }

    void Bad(string why) { linkBadAt = isl.Clock.Now; linkBad = why; isl.Ux.Kick("link:shake", 220); isl.Host.RequestFrame(); }

    void LinkBar(Canvas c, Ux ux, Box b, float t)
    {
        float shake = ux.Anim("link:shake", 0, SpringSpec.Wobbly);
        var field = b.Offset(shake, 0);
        float fh = ux.HoverT("link:field");
        bool bad = isl.Clock.Now - linkBadAt < 2.5;
        c.Fill(field, Col.White.A((linkFocused ? 0.13f : 0.08f + 0.04f * fh) * t), 12);
        if (linkFocused || bad) c.Stroke(field, (bad ? Col.Hex(0xff6b5a) : Paint.Accent(isl)).A(0.6f * t), 12, 1.2f);
        c.Icon(Glyph.Link, field.X + 18, field.CY, 13, Col.White.A(0.6f * t));
        // video or audio, and go: inside the field's right end
        float segW = 132, goW = 30;
        var seg = new Box(field.Right - segW - goW - 10, field.Y + 4, segW, field.H - 8);
        c.Fill(seg, Col.White.A(0.06f * t), seg.H / 2);
        float knob = ux.Anim("link:seg", linkAudio ? 1 : 0, SpringSpec.Snappy);
        var thumb = new Box(seg.X + 2 + knob * (seg.W / 2 - 2), seg.Y + 2, seg.W / 2 - 2, seg.H - 4);
        c.Fill(thumb, Col.White.A(0.16f * t), thumb.H / 2);
        for (int i = 0; i < 2; i++)
        {
            var half = new Box(seg.X + i * seg.W / 2, seg.Y, seg.W / 2, seg.H);
            bool on = (i == 1) == linkAudio;
            c.Icon(i == 0 ? Glyph.Video : Glyph.Music, half.X + 17, half.CY, 11, Col.White.A((on ? 0.95f : 0.5f) * t));
            c.Text(i == 0 ? "Video" : "Audio", new Box(half.X + 27, half.Y, half.W - 30, half.H), 11.5f, Col.White.A((on ? 0.95f : 0.5f) * t), FontWeight.SemiBold);
            bool audio = i == 1;
            ux.Add("link:seg" + i, half, () => { linkAudio = audio; isl.Host.RequestFrame(); }, half.H / 2);
        }
        bool ready = linkBox.Text.Trim().Length > 0;
        ux.IconButton("link:go", field.Right - goW / 2 - 6, field.CY, goW, Glyph.Download, StartLink, ready ? Blue : null, 13);
        var tb = new Box(field.X + 34, field.Y, seg.X - field.X - 40, field.H);
        if (bad && !linkFocused && linkBox.Text.Length == 0) c.Text(linkBad, tb, 12.5f, Col.Hex(0xff6b5a).A(t), FontWeight.Medium);
        else linkBox.Draw(c, tb, 13, linkFocused, isl.Clock.Now, Paint.Accent(isl));
        ux.Add("link:field", new Box(field.X, field.Y, seg.X - field.X - 4, field.H), () =>
        {
            linkFocused = true; noteFocused = false; timerFocused = false; isl.TakeKeyboard(); linkBox.Touch(isl.Clock.Now);
            // a link on the clipboard is what you came to paste: in it goes, ready for Enter
            // (not the one just downloaded: it's still on the clipboard when you come back for the next)
            if (linkBox.Text.Length == 0 && ClipboardText()?.Trim() is { Length: < 4000 } clip && Downloads.IsLink(clip) && isl.Svc?.Downloads?.Jobs.Any(j => j.Source == clip) != true) linkBox.Set(clip, true);
        }, 12, CursorKind.IBeam);
    }

    /// <summary>A job as a row: its ring or result, its name, what it's doing, and the one thing to do with it.</summary>
    void JobRow(Canvas c, Ux ux, DownloadJob j, Box row, float t)
    {
        string id = "job:" + j.Id;
        float h = ux.HoverT(id);
        row = row.Offset(ux.Anim(id + ":shake", 0, SpringSpec.Wobbly), 0);
        // the row itself is only for hovering (it lights up and shows its remove button); its buttons do things.
        // Added first, so the buttons, added after, sit above it: added last, it took their clicks (the folder
        // button opened the video). The island only hovers what answers a click, so it answers with nothing
        // a finished one opens with a click; the rest answer with nothing
        var file = j.State == "done" ? FileFacts.Of(j.Output) : default;
        var rz = ux.Add(id, row, file.Exists ? () => Services.Shell.Open(j.Output) : () => { }, 12, file.Exists ? CursorKind.Hand : CursorKind.Arrow);
        rz.Keyed = true;   // its buttons come with the focus
        // a finished one's file can be dragged straight out, into a chat, a folder, an editor
        if (file.Exists) rz.Drag = (x, y, final) => { if (final) return; ux.CancelPress(); isl.Host.StartFileDrag(new[] { j.Output }); };
        // everything else that can be done with it, with when it finished, in full, at the foot
        string when = null;
        if (!j.Active && j.Finished is DateTime fin)
            when = On(j.State == "done" ? (j.IsConversion ? Finished(j.Format) : "Downloaded") : j.State == "failed" ? "Failed" : "Canceled", fin, DateTime.Now, isl.Cfg.Use24Hour);
        if (!j.Active) rz.Hold = () => isl.OpenMenuHere(id, JobMenu(j, file), when);
        c.Fill(row, Col.White.A((0.06f + 0.03f * h) * t), 12);
        float cx = row.X + 22, cy = row.CY;
        char kindGlyph = j.Kind == "audio" ? Glyph.Music : j.Kind == "convert" ? Glyph.Convert : Glyph.Video;
        if (j.Active)
        {
            if (j.State != "running" || j.Progress <= 0.001) Paint.Spinner(c, cx, cy, 16, Col.White.A(0.8f), isl.Clock.Now, t);
            else
            {
                float pr = ux.Anim(id + ":p", j.Progress, SpringSpec.Smooth);
                c.Ring(cx, cy, 10, Blue.A(0.25f * t), 2.4f);
                c.Arc(cx, cy, 10, 0, MathF.PI * 2 * Math.Max(0.001f, pr), Blue.A(t), 2.4f);
                c.Icon(kindGlyph, cx, cy, 8, Col.White.A(0.85f * t));
            }
        }
        else if (j.State == "done")
        {
            // it comes in out of a heavy blur, growing a touch, so the finish resolves into focus instead of popping in
            // (only then: one scrolled into view finished long ago, and has its check)
            bool fresh = j.Finished is not DateTime at || Math.Abs((DateTime.Now - at).TotalSeconds) < 5;
            float d = ux.AnimFrom(id + ":done", fresh ? 0 : 1, 1, SpringSpec.Content);
            c.Blurred(10 * Math.Clamp(1 - d, 0, 1), () =>
            {
                c.Circle(cx, cy, 11 * (0.8f + 0.2f * d), Green.A(t));
                c.DrawnCheck(cx, cy, 15, (d - 0.15f) / 0.85f, Col.White.A(t), 2.2f);
            }, Math.Clamp(d * 1.4f, 0, 1));
        }
        else c.Icon(j.State == "cancelled" ? Glyph.Close : Glyph.Warning, cx, cy, 14, (j.State == "cancelled" ? Col.White.A(0.5f) : Orange).A(t));

        float right = row.Right - 10;
        // the action at the right end: cancel while it runs, then open, or try again
        // a browser's own download is canceled in the browser
        if (j.Active && j.Kind != "browser") { ux.IconButton(id + ":cancel", right - 13, cy, 26, Glyph.Close, () => isl.Svc.Downloads.Cancel(j), null, 10); right -= 32; }
        else if (file.Exists)
        {
            ux.IconButton(id + ":folder", right - 13, cy, 26, Glyph.Folder, () => Services.Shell.RevealInExplorer(j.Output), null, 11, tooltip: "Show in folder");
            right -= 32;
        }
        else if (j.State is "failed" or "cancelled")
        {
            ux.Pill(id + ":retry", new Box(right - 84, cy - 13, 84, 26), "Try again", () => { if (!isl.Svc.Downloads.Retry(j).Active) { ux.Kick(id + ":shake", 220); isl.Host.RequestFrame(); } }, Col.White, '\0', false, 11.5f);
            right -= 90;
        }
        if (!j.Active && !ux.TouchMode && (h > 0.3f || isl.MenuFor == id + ":more")) { More(ux, id + ":more", right - 13, cy, () => JobMenu(j, file), note: () => when); right -= 32; }
        var text = new Box(row.X + 42, row.Y, right - row.X - 46, row.H);
        c.Text(j.Label, new Box(text.X, row.Y + 5, text.W, 18), 12.5f, Col.White.A(0.92f * t), FontWeight.SemiBold);
        string desc = Describe(j) + (!j.Active && j.Finished is DateTime ago ? " · " + Ago(ago, DateTime.Now) : "");
        c.Text(desc, new Box(text.X, row.Y + 22, text.W, 16), 11, (j.State == "failed" ? Orange : Col.White.A(0.55f)).A(t), FontWeight.Medium);
        if (j.Active && j.State == "running" && j.Progress > 0.001)
        {
            float pr = ux.Anim(id + ":bar", j.Progress, SpringSpec.Smooth);
            var bar = new Box(row.X + 12, row.Bottom - 3, row.W - 24, 2);
            c.Fill(bar, Col.White.A(0.08f * t), 1);
            c.Fill(new Box(bar.X, bar.Y, bar.W * pr, bar.H), Blue.A(t), 1);
        }
    }

    internal static string Describe(DownloadJob j)
    {
        if (j.State == "failed") return j.Error;
        if (j.State == "cancelled") return "Canceled";
        if (j.State == "done")
        {
            string where = j.ToShelf ? "on the shelf" : Path.GetDirectoryName(j.Output) is { } d && string.Equals(d, KnownFolders.Downloads, StringComparison.OrdinalIgnoreCase) ? "in Downloads" : "in " + Path.GetFileName(Path.GetDirectoryName(j.Output));
            // a file that isn't there any more (moved, renamed, deleted) has no size to read: it counted as nothing,
            // which shows as "1 KB". Its size from when it finished, if that was kept, and where it went
            var f = FileFacts.Of(j.Output);
            bool here = f.Exists;
            long size = here && f.Size >= 0 ? f.Size : j.OutputBytes;
            string saved = Downloads.Saved(j), ext = Path.GetExtension(j.Output).TrimStart('.').ToUpperInvariant();
            return string.Join(" · ", new[] { j.More > 0 ? $"{j.More + 1} files" : null, ext, size > 0 ? Size(size) : null, saved, here ? where : "moved or deleted" }.Where(x => !string.IsNullOrEmpty(x)));
        }
        // a browser's: how much so far and how fast (its whole size isn't known)
        if (j.Kind == "browser") { double bs = j.ShownSpeed; return bs >= 1000 ? $"{j.Stage} · {Size((long)bs)}/s" : j.Stage; }
        if (j.State != "running" || j.Progress <= 0.001) return j.Stage;   // before there's anything to count, just what it's doing
        var parts = new List<string> { j.Stage, $"{j.Progress * 100:0}%" };
        double sp = j.ShownSpeed, eta = j.ShownEta;
        if (sp > 0) parts.Add(Size((long)sp) + "/s");
        if (eta > 0) parts.Add(eta < 60 ? $"{eta:0} s left" : $"{eta / 60:0} min left");
        return string.Join(" · ", parts);
    }

    internal static string Size(long b) => b >= 1_000_000_000 ? $"{b / 1e9:0.0} GB" : b >= 1_000_000 ? $"{b / 1e6:0.0} MB" : $"{Math.Max(1, b / 1000)} KB";

    static string Finished(string format) => format switch { "small" => "Compressed", "zip" => "Zipped", _ => "Converted" };

    /// <summary>The Downloads tab: the link bar, then the downloads (not conversions: they're on the Convert tab).</summary>
    void DownloadsTab(Canvas c, Ux ux, Box p, float t)
    {
        var dl = isl.Svc?.Downloads;
        if (dl == null) return;
        LinkBar(c, ux, new Box(p.X, p.Y, p.W, 36), t);
        var jobs = dl.Listed(conversions: false);
        var rest = new Box(p.X, p.Y + 50, p.W, p.H - 50);
        if (jobs.Count == 0)
        {
            Empty(c, new Box(rest.X, rest.Y - 6, rest.W, rest.H - spare), Glyph.Download, "Nothing downloaded yet", "Paste a link from YouTube or most other video sites, choose Video or Audio, and press Enter.", t);
            return;
        }
        int running = jobs.Count(j => j.Active);
        c.Text(running > 0 ? Going(jobs, "downloading") : jobs.Count == 1 ? "1 download" : $"{jobs.Count} downloads", new Box(rest.X + 2, rest.Y - 2, 200, 16), 11, Col.White.A(0.45f * t), FontWeight.SemiBold);
        ListButtons(ux, rest, jobs, "dl", "download", "dl");
        JobList(c, ux, new Box(rest.X, rest.Y + 24, rest.W, rest.H - 24), jobs, "dl", t);
    }

    /// <summary>"3 downloading, 2 waiting": what waits for its turn isn't counted as going.</summary>
    internal static string Going(List<DownloadJob> jobs, string word)
    {
        int waiting = jobs.Count(j => j.State == "queued"), going = jobs.Count(j => j.Active) - waiting;
        return going == 0 ? $"{waiting} waiting" : waiting == 0 ? $"{going} {word}" : $"{going} {word}, {waiting} waiting";
    }

    /// <summary>What can be done with a finished (or failed) one.</summary>
    List<MenuItem> JobMenu(DownloadJob j, FileFacts.Fact file)
    {
        var m = new List<MenuItem>();
        if (file.Exists)
        {
            m.Add(new("Open", Glyph.OpenFile, () => Services.Shell.Open(j.Output)));
            m.Add(new("Copy", Glyph.Copy, () => CopyFiles(new[] { j.Output })));
            if (isl.Cfg.Shelf && isl.Svc?.Shelf != null) m.Add(new("Keep on the shelf", Glyph.Pin, () => isl.Svc.Shelf.Add(new[] { j.Output })));
            m.Add(new("Convert or compress", Glyph.Convert, () => isl.ShowConvert(new[] { j.Output })));
        }
        if (!j.IsConversion && Downloads.IsLink(j.Source)) m.Add(new("Copy the link", Glyph.Link, () => CopyWords(j.Source)));
        m.Add(new("Remove from the list", Glyph.Delete, () => { isl.Ux.Dust.Blow("job:" + j.Id); isl.Svc.Downloads.Remove(j); }, true));
        return m;
    }

    /// <summary>A list's header: a menu to clear what's finished and, with more than one going, Cancel all.</summary>
    void ListButtons(Ux ux, Box rest, List<DownloadJob> jobs, string id, string kind, string key)
    {
        var dl = isl.Svc.Downloads;
        float x = rest.Right;
        if (jobs.Any(j => !j.Active)) { More(ux, id + ":more", x - 13, rest.Y + 7, () => new List<MenuItem> { new("Clear the list", Glyph.Delete, () => { var gone = jobs.Where(j => !j.Active).Select(j => "job:" + j.Id).ToHashSet(); ux.Dust.Blow(gone.Contains); dl.ClearHistory(kind); scroll[key] = 0; }, true) }, note: () => "The files stay"); x -= 36; }
        if (jobs.Count(j => j.Active && j.Kind != "browser") > 1) ux.Pill(id + ":cancel-all", new Box(x - 80, rest.Y - 4, 80, 22), "Cancel all", () => dl.CancelAll(kind == "convert"), Col.White, '\0', false, 11);
    }

    /// <summary>Jobs as rows, scrolling when there are more than fit. A row that moves (its turn came, it finished) glides
    /// to its new place.</summary>
    void JobList(Canvas c, Ux ux, Box list, List<DownloadJob> jobs, string key, float t)
    {
        const float rh = 50;
        float content = jobs.Count * rh - 6;
        float sc = Scrolled(ux, key, content, list.H);
        ux.Add(key + ":scroll", list, null, 0, CursorKind.Arrow).Wheel = (d, h) => { scroll[key] = Math.Clamp(scroll.GetValueOrDefault(key) - d / 120f * 50, 0, Math.Max(0, content - list.H)); isl.Host.RequestFrame(); };
        Bar(c, ux, key, list, sc, content, t);
        if (Paint.Scrolls(content, list.H)) list = new Box(list.X, list.Y, list.W - Paint.ScrollLane, list.H);
        c.FadeScroll(list, sc, content - list.H);
        for (int i = 0; i < jobs.Count; i++)
        {
            var row = new Box(list.X, list.Y + ux.Place("job:" + jobs[i].Id + ":at", i, SpringSpec.Smooth, 0.005) * rh - sc, list.W, rh - 6);
            if (row.Bottom < list.Y || row.Y > list.Bottom) continue;
            var job = jobs[i];
            ux.Dust.Row("job:" + job.Id, row, list, () => JobRow(c, ux, job, row, t));
        }
        c.Unfade();
    }
}
