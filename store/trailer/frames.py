"""The README's dark recordings as PNG frame sequences with the backdrop cut away (the island over a wallpaper in
the trailer), and the stills too. Writes frames/<clip>/NNNN.png and frames/index.json (each clip's frame times).

The island is cut out by its shape, not by color: a smooth rounded rectangle from its measured edges, solid inside,
with the notch's ears drawn as small curves where the sides meet the top. Keying by color made holes wherever the glow's dark
blue came close to the backdrop, frayed the edges, and took in the shadow as a dark rim."""
import json
from pathlib import Path
import numpy as np
from PIL import Image, ImageDraw, ImageFilter

ASSETS = Path(r"C:\Users\Scriptily\Documents\dirs\isola-notch\assets\readme")
OUT = Path(__file__).resolve().parent / "frames"
BG = np.array((13, 17, 23), dtype=np.float32)
CORE = 18     # summed channel difference that is surely the island (the shadow around it stays under this)
SOLID = 53    # the island's black body against the backdrop: a full-strength edge pixel
EAR = 7       # the notch's ears: the radius of the curve joining a side to the top edge


def corner_radius(core, xl, xr, bottom):
    """The island's lower corner radius, from whichever side has a clean edge: where its straight side stops
    (from the bottom up) and where its straight bottom starts (from the side in). Where the glow along the lower
    edge is nearly the backdrop's color the edge looks eaten away there and gives too big a radius, so the
    smallest of the four wins."""
    est = []
    for x0, step in ((xl, 1), (xr, -1)):
        col = core[:bottom + 1, x0 + step]                   # one pixel in from the side
        ys = np.flatnonzero(col)
        if len(ys):
            est.append(bottom - ys[-1])
    last = np.flatnonzero(core[bottom - 1]) if bottom > 0 else np.array([])
    if len(last):
        est += [last[0] - xl, xr - last[-1]]
    est = [e for e in est if e > 2]
    return float(np.clip(min(est) if est else 16, 6, 48))


def key(im):
    rgb = np.asarray(im.convert("RGB"), dtype=np.float32)
    h, w, _ = rgb.shape
    d = np.abs(rgb - BG).sum(axis=2)
    core = d > CORE
    rows = [np.flatnonzero(core[y]) for y in range(h // 3, 2 * h // 3)]
    rows = [r for r in rows if len(r)]
    ys = np.flatnonzero(core.any(axis=1))
    if not rows or not len(ys):
        return Image.new("RGBA", (w, h), (0, 0, 0, 0))
    xl, xr, bottom = int(np.median([r[0] for r in rows])), int(np.median([r[-1] for r in rows])), int(ys[-1])
    rad = corner_radius(core, xl, xr, bottom)
    # the body: a smooth rounded rectangle from the measured edges (drawn four times larger, then shrunk)
    S = 4
    big = Image.new("L", (w * S, h * S), 0)
    # a pixel in from the measured edge on the sides and bottom: that outermost row is half shadow, a dark rim
    g = ImageDraw.Draw(big)
    left, right = (xl + 1) * S, xr * S
    g.rounded_rectangle((left, -rad * 2 * S, right, bottom * S), radius=rad * S, fill=255)
    # the notch's ears: small inward curves where the sides meet the top edge (measured at about 7 px)
    e = EAR * S
    g.rectangle((right, -S, right + e, e), fill=255); g.ellipse((right, 0, right + 2 * e, 2 * e), fill=0)
    g.rectangle((left - e, -S, left, e), fill=255); g.ellipse((left - 2 * e, 0, left, 2 * e), fill=0)
    a = np.asarray(big.resize((w, h), Image.BOX), dtype=np.float32) / 255
    # un-mix the backdrop from partly transparent pixels, so no dark fringe is left around the island
    with np.errstate(divide="ignore", invalid="ignore"):
        fg = np.where(a[..., None] > 0.01, (rgb - (1 - a[..., None]) * BG) / np.maximum(a[..., None], 0.01), 0)
    fg = np.clip(fg, 0, 255)
    return Image.fromarray(np.dstack([fg, a * 255]).astype(np.uint8), "RGBA")


index = {}
for clip in ("lyrics", "music", "popups", "focus", "downloads", "search", "open", "tour"):
    im = Image.open(ASSETS / f"{clip}-dark.webp")
    d = OUT / clip
    d.mkdir(parents=True, exist_ok=True)
    times, t = [], 0.0
    for i in range(im.n_frames):
        im.seek(i)
        dur = im.info.get("duration", 33) / 1000
        key(im).save(d / f"{i:04d}.png")
        times.append(round(t, 4))
        t += dur
    index[clip] = {"frames": im.n_frames, "times": times, "length": round(t, 4), "w": im.width, "h": im.height}
    print(clip, im.n_frames, "frames", round(t, 2), "s", im.size)
for still in ("home", "weather", "notes", "timer", "media", "shelf", "commands", "clipboard", "devices"):
    im = Image.open(ASSETS / f"{still}-dark.png")
    key(im).save(OUT / f"{still}.png")
    index[still] = {"w": im.width, "h": im.height}
(OUT / "index.json").write_text(json.dumps(index))
print("ok")
