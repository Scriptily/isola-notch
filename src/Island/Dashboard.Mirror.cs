using Isola.App;
using Isola.Render;
using Isola.Services;
using Vortice.Direct2D1;
using Box = Isola.Render.Box;
using FontWeight = Vortice.DirectWrite.FontWeight;

namespace Isola.Island;

// The Mirror tab: the camera's picture, flipped like a mirror, for a check before a call. The camera runs only while
// this tab is on screen (CameraMirror lets it go when the tab stops being drawn), and only once asked for each time the
// tab is opened: landing on it by a stray click or scroll never shows the camera.
public sealed partial class DashboardPage
{
    ID2D1Bitmap1 mirrorBmp;
    int mirrorNo = -1, mirrorGen, mirrorW, mirrorH;
    // asked for on this visit; a visit ends when the tab has gone undrawn a moment (another tab, the island closed)
    bool mirrorAsked;
    double mirrorSeen = double.NegativeInfinity;
    const double MirrorVisitGap = 0.25;

    void MirrorTab(Canvas c, Ux ux, Box p, float t)
    {
        var m = isl.Svc?.Mirror;
        if (m == null) return;
        double now = isl.Clock.Now;
        if (now - mirrorSeen > MirrorVisitGap) mirrorAsked = false;
        mirrorSeen = now;

        // 16:9, as tall as the panel allows, centered
        float h = p.H - 6, w = h * 16 / 9;
        if (w > p.W) (w, h) = (p.W, p.W * 9 / 16);
        var box = new Box(p.CX - w / 2, p.Y + 2, w, h);
        const float r = 16;
        if (!mirrorAsked)
        {
            DropMirror();
            c.Fill(box, Col.White.A(0.05f * t), r);
            Empty(c, new Box(box.X, box.Y, box.W, box.H - 30), Glyph.Video, "Camera off", "It turns on only when you ask, each time you open this tab.", t);
            float bw = ux.PillWidth("Turn on camera", true, 12);
            ux.Pill("mirror:start", new Box(box.CX - bw / 2, box.Bottom - 52, bw, 32), "Turn on camera", () => { mirrorAsked = true; isl.Host.RequestFrame(); },
                Col.White, Glyph.Video, false, 12);
            return;
        }
        m.Want();
        var f = m.Frame;
        if (f.px == null) DropMirror();
        else if (f.no != mirrorNo || mirrorBmp == null || mirrorGen != Gfx.Generation)
        {
            // the same size: the pixels copied into the bitmap there is, not a new one 30 times a second
            if (mirrorBmp != null && mirrorGen == Gfx.Generation && mirrorW == f.w && mirrorH == f.h)
                unsafe { fixed (byte* px = f.px) mirrorBmp.CopyFromMemory((nint)px, (uint)(f.w * 4)); }
            else
            {
                mirrorBmp?.Dispose();
                mirrorBmp = Canvas.FromBgra(c.C, f.px, f.w, f.h);
                (mirrorGen, mirrorW, mirrorH) = (Gfx.Generation, f.w, f.h);
            }
            mirrorNo = f.no;
        }

        bool live = m.Current == CameraMirror.State.On && mirrorBmp != null;
        float shown = ux.Anim("mirror:in", live ? 1 : 0, SpringSpec.Content);
        c.Fill(box, Col.White.A(0.05f * t), r);
        if (shown > 0.01f) c.Image(mirrorBmp, box, shown * t, r);
        switch (m.Current)
        {
            case CameraMirror.State.Off or CameraMirror.State.Starting when !live:
                Paint.Spinner(c, box.CX, box.CY, 22, Col.White.A(0.7f), isl.Clock.Now, t * (1 - shown));
                break;
            case CameraMirror.State.NoCamera:
                Empty(c, box, Glyph.Video, "No camera found", "Plug one in, or turn it on if it has a switch.", t);
                break;
            case CameraMirror.State.Blocked:
                Empty(c, box, Glyph.Video, "The camera is blocked", "Windows' privacy settings keep apps from using it.", t);
                float pw = ux.PillWidth("Privacy settings", true, 12);
                ux.Pill("mirror:privacy", new Box(box.CX - pw / 2, box.Bottom - 46, pw, 30), "Privacy settings", () => isl.OpenLink("ms-settings:privacy-webcam"), Col.White, Glyph.Settings, false, 12);
                break;
            case CameraMirror.State.Failed:
                Empty(c, box, Glyph.Video, "Couldn't start the camera", "Another app may be holding on to it.", t);
                break;
        }
    }

    void DropMirror()
    {
        mirrorBmp?.Dispose(); mirrorBmp = null; mirrorNo = -1;
    }
}
