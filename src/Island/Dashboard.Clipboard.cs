using System.Globalization;
using Isola.App;
using Isola.Render;
using Isola.Services;
using Box = Isola.Render.Box;
using FontWeight = Vortice.DirectWrite.FontWeight;

namespace Isola.Island;

/// <summary>
/// The Clipboard tab: Windows' history (the Win+V list) under a search field, with what you pinned above it.
/// </summary>
public sealed partial class DashboardPage
{
    readonly TextBox clipBox = new() { Placeholder = "Search what you copied", MaxLength = 200 };
    bool clipFocused;

    void InitClipboard()
    {
        // Enter copies the first match: search, Enter, paste
        clipBox.Submit = () => { if (ClipRowList().FirstOrDefault(r => r.Item != null) is { Item: { } first } row) CopyClip(first, row.Pin); };
        // Esc empties the search first, then leaves the field
        clipBox.Escape = () => { if (clipBox.Text.Length > 0) clipBox.Set(""); else { clipFocused = false; isl.DoneTyping(); } isl.Host.RequestFrame(); };
    }

    /// <summary>Does the clip match the search: any part of its text, ignoring case and accents ("cafe" finds "Café").</summary>
    internal static bool ClipMatches(string text, string query) =>
        query.Length == 0 || Fold(text).Contains(Fold(query), StringComparison.Ordinal);

    /// <summary>Text with its accents taken off and its case folded.</summary>
    internal static string Fold(string s) => App.Letters.Bare(s).ToUpperInvariant();

    /// <summary>The rows, top to bottom: the pins that match, then the history that matches and isn't pinned.</summary>
    List<Services.ClipRow> ClipRowList() => ClipRows.Of(isl.Svc?.Clipboard, isl.Svc?.ClipPins, clipBox.Text, pinView);
    readonly Dictionary<string, ClipItem> pinView = new();

    void CopyClip(ClipItem item, PinnedClip pin)
    {
        isl.Svc.Clipboard.Copy(item, pin, ok => Copied(item, ok));
    }

    void Copied(ClipItem item, bool ok)
    {
        if (!ok)
        {
            isl.Alert(new Alert { Key = "clip:failed", Kind = "info", Title = "Couldn't copy it", Subtitle = "Another app is using the clipboard. Try again", Glyph = Glyph.Clipboard, Accent = Col.Gray(0.6f), Seconds = 2.6, Sound = Services.Sounds.Notice });
            return;
        }
        copiedFlash = item.Id; copiedAt = isl.Clock.Now;
        isl.Host.RequestFrame();
    }

    void Clipboard(Canvas c, Ux ux, Box p, float t)
    {
        var cb = isl.Svc?.Clipboard;
        if (cb == null) return;
        var pins = isl.Svc?.ClipPins;
        int pinCount = pins?.Items.Count ?? 0;
        if (cb.Items.Count == 0 && pinCount == 0 && !cb.Loaded)
        {
            // the first read of the history is still out: rows in its shape, not "empty"
            for (int k = 0; k < 4; k++) Paint.SkeletonRow(c, new Box(p.X, p.Y + 26 + k * 48, p.W, 44), isl.Clock.Now, t * (1 - 0.18f * k), k);
            return;
        }
        if (cb.Items.Count == 0 && pinCount == 0)
        {
            Empty(c, p, Glyph.Clipboard, "Clipboard history is empty", cb.WindowsHistory ? "Things you copy show up here - the same list as Win+V." : "Things you copy show up here. Turn on Windows' clipboard history to see its Win+V list too.", t);
            if (!cb.WindowsHistory) Appears(c, () => ux.Pill("clip:enable", Box.Centered(p.CX, p.Bottom - 18, 190, 30), "Clipboard settings", () => Services.Shell.Open("ms-settings:clipboard"), Col.White, Glyph.Settings));
            return;
        }

        // the search field, and what else there is to do beside it
        var field = new Box(p.X, p.Y - 6, p.W - (cb.Items.Count > 0 ? 36 : 0), 28);
        float fh = ux.HoverT("clip:field");
        c.Fill(field, Col.White.A((clipFocused ? 0.13f : 0.07f + 0.04f * fh) * t), 14);
        if (clipFocused) c.Stroke(field, Paint.Accent(isl).A(0.6f * t), 14, 1.2f);
        c.Icon(Glyph.Search, field.X + 16, field.CY, 12, Col.White.A(0.55f * t));
        var tb = new Box(field.X + 30, field.Y, field.W - 60, field.H);
        clipBox.Draw(c, tb, 12.5f, clipFocused, isl.Clock.Now, Paint.Accent(isl));
        ux.Add("clip:field", field, () => { clipFocused = true; isl.TakeKeyboard(); clipBox.Touch(isl.Clock.Now); }, 14, CursorKind.IBeam);
        if (clipBox.Text.Length > 0) ux.IconButton("clip:clearq", field.Right - 16, field.CY, 26, Glyph.Close, () => { clipBox.Set(""); isl.Host.RequestFrame(); }, null, 10);
        if (cb.Items.Count > 0)
        {
            // clearing empties Windows' own history too, for good: a click further away than a button that sat beside the search
            More(ux, "clip:more", p.Right - 13, field.CY, () => new List<MenuItem> { new("Clear the history", Glyph.Delete, () => { ux.Dust.Blow(k => k.StartsWith("clip:")); cb.Clear(); }, true) }, note: pinCount > 0 ? () => "What you pinned stays" : null);
        }

        var rows = ClipRowList();
        var list = new Box(p.X, p.Y + 30, p.W, p.H - 30);
        if (rows.Count == 0)
        {
            c.Text($"Nothing you copied has “{clipBox.Text.Trim()}” in it", new Box(list.X, list.Y + 30, list.W, 20), 12.5f, Col.White.A(0.5f * t), FontWeight.Medium, HAlign.Center);
            return;
        }
        float RowH(Services.ClipRow r) => r.Label != null ? 22 : r.Item.Kind == "image" ? 84 : 44;
        float total = rows.Sum(RowH);
        float sc = Scrolled(ux, "clip", total, list.H);
        var clipScroll = ux.Add("clip:scroll", list, null, 0, CursorKind.Arrow); clipScroll.ScrollPx = 44; clipScroll.Wheel = (d, h) => { scroll["clip"] = Math.Clamp(scroll.GetValueOrDefault("clip") - d / 120f * 44, 0, Math.Max(0, total - list.H)); isl.Host.RequestFrame(); };
        Bar(c, ux, "clip", list, sc, total, t);
        if (Paint.Scrolls(total, list.H)) list = new Box(list.X, list.Y, list.W - Paint.ScrollLane, list.H);
        c.FadeScroll(list, sc, total - list.H);
        float at = 0;
        foreach (var r in rows)
        {
            float rh = RowH(r), y = list.Y - sc + at + ux.Dust.Under("clips", at);
            if (y + rh >= list.Y && y <= list.Bottom)
            {
                if (r.Label != null) c.Text(r.Label, new Box(list.X + 4, y, 200, 18), 11, Col.White.A(0.45f * t), FontWeight.SemiBold);
                else
                {
                    var row = new Box(list.X, y, list.W, rh - 4);
                    // (a pin isn't cleared with the history)
                    ux.Dust.Row((r.Pin != null ? "pinned:" : "clip:") + r.Item.Id, row, list, () => ClipRow(c, ux, r.Item, r.Pin, row, t), "clips", at, rh);
                }
            }
            at += rh;
        }
        c.Unfade();
    }

    void ClipRow(Canvas c, Ux ux, ClipItem item, PinnedClip pin, Box row, float t)
    {
        var cb = isl.Svc.Clipboard; var pins = isl.Svc?.ClipPins;
        string id = "clip:" + item.Id;
        float h = ux.HoverT(id);
        c.Fill(row, Col.White.A((0.05f + 0.06f * h) * t), 10);
        char g = item.Kind switch { "image" => '', "files" => Glyph.Folder, "text" => Glyph.Note, _ => Glyph.Clipboard };
        bool hidden = isl.Cfg.BlurSensitive && item.Kind == "text" && Sensitive.Is(item.Text);
        if (!hidden) c.Icon(g, row.X + 18, row.Y + 20, 13, Col.White.A(0.5f * t));
        if (item.Kind == "image")
        {
            var img = item.Image == null ? null : Paint.Small(c, "clip:" + item.Id, item.Image);
            if (img != null) c.Image(img, new Box(row.X + 36, row.Y + 6, 120, row.H - 12), t, 8);
        }
        else
        {
            void Words() => c.Text(item.Line, new Box(row.X + 36, row.Y, row.W - 110, row.H), 12.5f, Col.White.A(0.88f * t), FontWeight.Normal);
            if (hidden) ux.CoverLock(row.X + 18, row.Y + 20, ux.Covered("cover:" + id, ux.Over(id), new Box(row.X + 32, row.Y + 1, row.W - 102, row.H - 2), Words, ShownNow(id)), t);
            else Words();
        }
        // how long ago at rest; with the pointer on it, its two buttons in the same place
        bool flash = copiedFlash == item.Id && isl.Clock.Now - copiedAt < 1.2;
        float act = ux.TouchMode ? 0 : ux.Anim(id + ":act", h > 0.5f && !flash ? 1 : 0, SpringSpec.Snappy);
        // how long ago, like Recent and the shelf; the time itself on hover
        ux.SwapText(id + ":ago", flash ? "Copied" : Ago(item.At, DateTime.Now), new Box(row.Right - 76, row.Y, 64, 40), 11, (flash ? Col.Hex(0x34c759) : Col.White).A((flash ? 0.9f : 0.5f) * t * (1 - act)), FontWeight.SemiBold, HAlign.Right);
        if (flash) isl.Host.RequestFrame();
        var ci = item; var cp = pin;
        ux.Add(id, row, () => CopyClip(ci, cp), 10);
        if (ux.Find(id) is { } rz)
        {
            rz.Tooltip = On(pin != null ? "Pinned" : "Copied", ci.At, DateTime.Now, isl.Cfg.Use24Hour);
            // a finger has no hover to bring the buttons: held on the row, the same in words
            rz.Hold = () =>
            {
                var m = new List<MenuItem>();
                if (pins != null && (cp != null || ClipPins.CanPin(ci))) m.Add(new(cp != null ? "Unpin" : "Pin to the top", cp != null ? Glyph.Unpin : Glyph.Pin, () => { if (cp != null) pins.Remove(cp); else pins.Toggle(ci); }));
                if (hidden) m.Add(new("Show it", Glyph.Eye, () => ShowCovered(id)));
                if (cp == null) m.Add(new("Delete", Glyph.Delete, () => { ux.Dust.Blow(id); cb.Delete(ci); }, true));
                isl.OpenMenuHere(id, m, On(cp != null ? "Pinned" : "Copied", ci.At, DateTime.Now, isl.Cfg.Use24Hour));
            };
        }
        if (act < 0.3f) return;
        c.Push(null, act);
        // pin (filled and lit when pinned) and remove: a pinned row's remove unpins it
        if (pins != null && (pin != null || ClipPins.CanPin(item)))
        {
            ux.IconButton(id + ":pin", row.Right - 20 - ux.Apart(30), row.Y + 20, 26, pin != null ? Glyph.Unpin : Glyph.Pin, () => { if (cp != null) pins.Remove(cp); else pins.Toggle(ci); isl.Host.RequestFrame(); }, pin != null ? Paint.Accent(isl) : null, 11);
            if (ux.Find(id + ":pin") is { } z) z.Tooltip = pin != null ? "Unpin" : "Pin to the top";
        }
        if (pin == null) ux.IconButton(id + ":del", row.Right - 20, row.Y + 20, 26, Glyph.Delete, () => { ux.Dust.Blow(id); cb.Delete(ci); }, null, 11, tooltip: "Delete");
        c.Pop();
    }
}
