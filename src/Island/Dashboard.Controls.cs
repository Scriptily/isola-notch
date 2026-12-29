using Isola.App;
using Isola.Render;
using Isola.Services;
using Vortice.Mathematics;
using Box = Isola.Render.Box;
using FontWeight = Vortice.DirectWrite.FontWeight;

namespace Isola.Island;

// The Controls tab: Wi-Fi, Windows' Focus and Night light as tiles, the power mode, and a slider for the built-in
// screen's brightness. Bluetooth and the volume are here only while the tab that has them for its subject isn't on the
// island (Devices, Sound): the same switch in two tabs is one to wonder about.
public sealed partial class DashboardPage
{
    double lastSwitchRead = -10;

    bool ControlsBluetooth => isl.Svc?.Bluetooth?.Missing != true && !Tabs().Any(x => x.Id == "devices");
    bool ControlsVolume => isl.Svc?.Audio != null && !Tabs().Any(x => x.Id == "sound");
    /// <summary>What the Controls tab holds now, top to bottom: the tiles, the power mode, then a row for each slider.</summary>
    float ControlsHeight() => isl.Svc?.Switches is not { } sw ? 190 : 72 + 14 + 20 + 32
        + (sw.Brightness != null ? 14 + 34 : 0) + (ControlsVolume ? (sw.Brightness != null ? 4 : 14) + 34 : 0) + 8;

    void Controls(Canvas c, Ux ux, Box p, float t)
    {
        var sw = isl.Svc?.Switches;
        if (sw == null) { Empty(c, p, Glyph.ToggleOn, "Controls unavailable", "Windows didn't answer.", t); return; }
        // the power mode and brightness change from Windows too, with no event to say so: read again while shown
        if (isl.Clock.Now - lastSwitchRead > 2) { sw.Refresh(); lastSwitchRead = isl.Clock.Now; }
        var bt = isl.Svc.Bluetooth;
        var accent = Paint.Accent(isl);

        bool withBt = ControlsBluetooth;
        int tiles = withBt ? 4 : 3, at = 0;
        float gap = 10, tw = (p.W - gap * (tiles - 1)) / tiles, th = 72;
        float y = p.Y;
        Box Next() => new(p.X + at++ * (tw + gap), y, tw, th);
        Tile(c, ux, "ctl:wifi", Next(), Glyph.Wifi, "Wi-Fi",
            sw.WifiOn == null ? "No Wi-Fi" : sw.WifiSwitching ? "Switching…" : sw.WifiOn == true ? "On" : "Off",
            sw.WifiOn == true, sw.WifiOn != null && !sw.WifiSwitching, () => _ = sw.SetWifi(sw.WifiOn != true), t);
        bool btOn = bt?.RadioOn == true;
        if (withBt) Tile(c, ux, "ctl:bt", Next(), Glyph.Bluetooth, "Bluetooth",
            bt?.Available != true ? "No Bluetooth" : bt.Switching ? "Switching…" : btOn ? "On" : "Off",
            btOn, bt?.Available == true && !bt.Switching, () => _ = bt.SetRadio(!btOn), t);
        Tile(c, ux, "ctl:focus", Next(), '\uE7ED', "Focus",
            !sw.FocusSupported ? "Needs Windows 11" : sw.FocusOn ? "On" : sw.FocusOpens ? "In Settings" : "Off",
            sw.FocusOn, sw.FocusSupported, () => sw.SetFocus(!sw.FocusOn), t,
            tip: sw.FocusOpens ? "Opens Windows' Focus page: Windows doesn't let Isola start it. The island keeps notices in Recent while it's on"
                : "Windows' Focus: do not disturb, and the island keeps notices in Recent until it ends");
        // night light switched here; where Windows' record of it can't be set (the Store version), its settings page,
        // said with an arrow
        if (sw.NightLightOn is bool night)
            Tile(c, ux, "ctl:night", Next(), Glyph.Moon, "Night light", night ? "On" : "Off",
                night, true, () => sw.SetNightLight(!night), t, tip: "Warmer colors, easier on the eyes at night");
        else
            Tile(c, ux, "ctl:night", Next(), Glyph.Moon, "Night light", "Settings",
                false, true, () => sw.SetNightLight(true), t, link: true);
        y += th + 14;

        // power mode: Windows offers it with the Balanced plan only, and greys it out otherwise
        // a laptop keeps one for plugged in and one for on battery (Settings -> System -> Power & battery): this sets
        // the one in use now, and says which
        var bat = isl.Svc?.Battery;
        string which = bat is { Present: true } ? (bat.OnAc ? " \u00b7 PLUGGED IN" : " \u00b7 ON BATTERY") : "";
        c.Text("POWER MODE" + which, new Box(p.X, y, 300, 16), 10.5f, Col.White.A(0.45f * t), FontWeight.Bold);
        y += 20;
        var seg = new Box(p.X, y, p.W, 32);
        if (sw.PowerAvailable)
        {
            c.Fill(seg, Col.White.A(0.07f * t), seg.H / 2);
            float pw = seg.W / 3;
            if (sw.PowerMode >= 0)
            {
                float knob = ux.Anim("ctl:power", sw.PowerMode, SpringSpec.Snappy);
                c.Fill(new Box(seg.X + 2 + knob * pw, seg.Y + 2, pw - 4, seg.H - 4), Col.White.A(0.16f * t), (seg.H - 4) / 2);
            }
            for (int i = 0; i < 3; i++)
            {
                var part = new Box(seg.X + i * pw, seg.Y, pw, seg.H);
                c.Text(QuickSwitches.PowerNames[i], part, 12, Col.White.A((sw.PowerMode == i ? 0.95f : 0.55f) * t), FontWeight.SemiBold, HAlign.Center);
                int k = i;
                ux.Add("ctl:power:" + i, part, () => sw.SetPowerMode(k), seg.H / 2);
            }
        }
        else
        {
            float h = ux.HoverT("ctl:power:plan");
            c.Fill(seg, Col.White.A((0.05f + 0.03f * h) * t), seg.H / 2);
            c.Text("Set by your power plan", seg.Inset(16, 0), 12, Col.White.A(0.5f * t), FontWeight.Medium);
            c.Icon(Glyph.Forward, seg.Right - 18 + 3 * h, seg.CY, 11, Col.White.A(0.5f * t));
            ux.Add("ctl:power:plan", seg, () => Services.Shell.Open("ms-settings:powersleep"), seg.H / 2);
        }
        y += seg.H + 14;

        // the built-in screen (none on a desktop: the row isn't there), then the volume
        if (sw.Brightness is int level)
        {
            SliderRow(c, ux, "ctl:bright", new Box(p.X, y, p.W, 34), Glyph.Brightness, level / 100f,
                (v, fin) => sw.SetBrightness((int)Math.Round(v * 100)), null, $"{level}", t);
            y += 38;
        }
        var au = isl.Svc.Audio;
        if (ControlsVolume)
            SliderRow(c, ux, "ctl:vol", new Box(p.X, y, p.W, 34), au.Muted ? Glyph.Mute : Glyph.Volume3, au.Volume,
                (v, fin) => { if (au.Muted && v > au.Volume) au.ToggleMute(); au.SetVolume(v); }, au.ToggleMute, $"{Math.Round(au.Volume * 100)}", t,
                iconTint: au.Muted ? Col.Hex(0xff453a) : null, off: au.Muted || au.Fixed, locked: au.Fixed ? "This device has a fixed volume" : null);   // turned up, it's heard again, as with the volume keys
    }

    /// <summary>A switch as a tile: its icon, name and state, filled with the accent while on.</summary>
    void Tile(Canvas c, Ux ux, string id, Box b, char glyph, string label, string state, bool on, bool enabled, Action click, float t,
        string tip = null, bool link = false)
    {
        float h = enabled ? ux.HoverT(id) : 0;
        float pr = ux.PressT(id);
        var bb = b.Scale(1 - 0.03f * pr);
        float onT = ux.Anim(id + ":on", on ? 1 : 0, SpringSpec.Snappy);
        float a = (enabled ? 1 : 0.45f) * t;
        c.Fill(bb, Col.White.A((0.08f + 0.04f * h) * (1 - onT) * a), 16);
        var accent = Paint.Accent(isl);
        if (onT > 0.01f) c.Fill(bb, accent.A(onT * a), 16);
        // the ink follows the fill: white on the dark tile, and dark on a light accent (one taken from a video) that
        // white washed out on
        var ink = Col.Mix(Col.White, Col.InkOn(accent), onT);
        c.Icon(glyph, bb.X + 22, bb.Y + 22, 15, ink.A((0.75f + 0.25f * onT) * a));
        if (link) c.Icon(Glyph.Forward, bb.Right - 18 + 3 * h, bb.Y + 22, 10, ink.A(0.5f * a));
        c.Text(label, new Box(bb.X + 14, bb.Y + 36, bb.W - 20, 18), 12.5f, ink.A(0.95f * a), FontWeight.SemiBold);
        c.Text(state, new Box(bb.X + 14, bb.Y + 52, bb.W - 20, 15), 11, ink.A((0.55f + 0.25f * onT) * a), FontWeight.Medium);
        if (enabled) { var z = ux.Add(id, b, click, 16); if (tip != null) z.Tooltip = tip; }
    }

    /// <summary>An icon (a button when <paramref name="iconClick"/> is given), a slider and its value.</summary>
    void SliderRow(Canvas c, Ux ux, string id, Box row, char glyph, float value, Action<float, bool> set, Action iconClick, string shown, float t,
        Color4? iconTint = null, bool off = false, string locked = null)
    {
        if (iconClick != null) ux.IconButton(id + ":icon", row.X + 16, row.CY, 32, glyph, iconClick, iconTint, 14);
        else c.Icon(glyph, row.X + 16, row.CY, 14, Col.White.A(0.75f * t));
        ux.Slider(id, new Box(row.X + 42, row.CY - 6, row.W - 42 - 48, 12), value, set, (off ? Col.Gray(0.5f) : Col.White).A(0.9f * t), 5, wheelStep: 0.02f, locked: locked);
        c.Text(shown, new Box(row.Right - 40, row.Y, 40, row.H), 12, Col.White.A(0.55f * t), FontWeight.Medium, HAlign.Right);
    }
}
