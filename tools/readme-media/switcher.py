"""The README's window switcher animation, dark and light.

Draws a made-up desktop and the windows on it (a plan, a page, photos, a video that plays, a chat, a budget, an inbox;
every name and number invented), has the tests' runner open the real switcher over them, driven by its own keys
(tests/SwitchReel.cs: drawn off screen, nothing shown, no input sent, this computer's windows never looked at), and
writes WebPs.

    python tools\\readme-media\\switcher.py            # both, into assets/readme/switcher-{dark,light}.webp
    python tools\\readme-media\\switcher.py dark
"""
import json, math, os, subprocess, sys
from PIL import Image, ImageChops, ImageColor, ImageDraw

import capture
from capture import K, ROOT, oklch

WORK = capture.WORK.parent / 'switcher'
W, H, OUT_W = 1280, 800, 900
WORKAREA = H - 64                        # what a taskbar would leave
capture.W, capture.H = W, H
EXE = ROOT / 'tests' / 'bin' / 'Release' / 'net10.0-windows10.0.26100.0' / 'win-x64' / 'Isola.Tests.exe'
BAR = 38
S = 1                                    # how many pixels a pixel of these windows gets: more for the Store's 4K pictures


class Pen:
    """ImageDraw at S times the size: the windows below are laid out in their own pixels whatever it is. ImageDraw's
    own lines and round shapes have jagged edges, so these are drawn at FINE times the size and brought down."""
    FINE = 8
    def __init__(self, img): self.img, self.d = img, ImageDraw.Draw(img, 'RGBA')
    def smooth(self, xy, room, fill, paint):
        """What paint draws in the box around xy (pixels), with soft edges, in this color."""
        xs, ys = [v[0] for v in xy], [v[1] for v in xy]; n = self.FINE
        x0, y0 = math.floor(min(xs) - room), math.floor(min(ys) - room); x1, y1 = math.ceil(max(xs) + room) + 1, math.ceil(max(ys) + room) + 1
        mask = Image.new('L', ((x1 - x0) * n, (y1 - y0) * n), 0)
        paint(ImageDraw.Draw(mask), lambda x, y: ((x - x0) * n, (y - y0) * n), n)
        mask = mask.resize((x1 - x0, y1 - y0), Image.BOX)
        color = ImageColor.getrgb(fill) if isinstance(fill, str) else tuple(fill)
        if len(color) > 3: mask = mask.point(lambda v: round(v * color[3] / 255))
        self.img.paste(Image.new('RGB', mask.size, color[:3]), (x0, y0), mask)
    def up(self, v): return type(v)(self.up(x) for x in v) if isinstance(v, (tuple, list)) else v * S
    def textlength(self, text, font): return self.d.textlength(text, font=font) / S
    def text(self, xy, *a, **k): self.d.text(self.up(xy), *a, **k)
    def line(self, xy, fill=None, width=1):
        if not isinstance(xy[0], (tuple, list)): xy = list(zip(xy[::2], xy[1::2]))
        pts = [(x * S + S / 2, y * S + S / 2) for x, y in xy]; w = width * S
        if all(a[0] == b[0] or a[1] == b[1] for a, b in zip(pts, pts[1:])): self.d.line(self.up(tuple(map(tuple, xy))), fill=fill, width=w); return
        def paint(d, at, n):
            d.line([at(*p) for p in pts], fill=255, width=round(w * n))
            for p in pts: (x, y), r = at(*p), w * n / 2; d.ellipse((x - r, y - r, x + r, y + r), fill=255)   # round ends and corners
        self.smooth(pts, w, fill, paint)
    def rectangle(self, xy, fill=None, outline=None): self.d.rectangle(self.up(xy), fill=fill, outline=outline, width=S)
    def ellipse(self, xy, fill=None):
        x0, y0, x1, y1 = self.up(tuple(xy))
        self.smooth(((x0, y0), (x1, y1)), 1, fill, lambda d, at, n: d.ellipse((*at(x0, y0), *at(x1, y1)), fill=255))
    def rounded_rectangle(self, xy, r, fill=None, outline=None):
        x0, y0, x1, y1 = self.up(tuple(xy)); x1 += 1; y1 += 1; r *= S   # ImageDraw's far edge is part of the shape
        def shape(d, at, n, inset, v):
            d.rounded_rectangle((*at(x0 + inset, y0 + inset), *(q - 1 for q in at(x1 - inset, y1 - inset))), max(0, r - inset) * n, fill=v)
        if fill is not None: self.smooth(((x0, y0), (x1, y1)), 1, fill, lambda d, at, n: shape(d, at, n, 0, 255))
        if outline is not None:
            def ring(d, at, n): shape(d, at, n, 0, 255); shape(d, at, n, S, 0)
            self.smooth(((x0, y0), (x1, y1)), 1, outline, ring)


def font(name, size): return capture.font(name, size * S)


class Look:
    def __init__(self, dark):
        self.dark = dark
        self.surface = oklch(0.23, 0.01, 270) if dark else (255, 255, 255)
        self.raised = oklch(0.29, 0.012, 270) if dark else oklch(0.965, 0.005, 260)
        self.ink = (236, 238, 242) if dark else (31, 35, 40)
        self.soft = (*self.ink, 150)
        self.edge = (255, 255, 255, 28) if dark else (0, 0, 0, 30)


def hills(w, h, hue, sun=True):
    """A small landscape in one hue: hills under a low sun."""
    s = 2 * S
    img = Image.new('RGB', (w * s, h * s))
    d = ImageDraw.Draw(img)
    for y in range(h * s):
        t = y / (h * s)
        d.line((0, y, w * s, y), fill=oklch(0.62 + 0.26 * t, 0.10, hue + 70 * t))
    if sun:
        r = h * s * 0.11
        cx, cy = w * s * 0.68, h * s * 0.40
        d.ellipse((cx - r, cy - r, cx + r, cy + r), fill=oklch(0.95, 0.08, 90))
    for base, amp, wave, off, light in ((0.62, 0.09, 0.9, 0.4, 0.52), (0.75, 0.07, 0.6, 2.1, 0.40), (0.88, 0.05, 0.45, 4.0, 0.29)):
        top = [(x, (base + amp * math.sin(x / (w * s) / wave * 2 * math.pi + off)) * h * s) for x in range(0, w * s + 5, 4)]
        d.polygon([(0, h * s), *top, (w * s, h * s)], fill=oklch(light, 0.09, hue + 10))
    return img.resize((w * S, h * S), Image.LANCZOS)


def frame(title, w, h, look):
    """A window with its title bar; what's in it goes under BAR."""
    img = Image.new('RGB', (w * S, h * S), look.surface)
    d = Pen(img)
    d.text((16, BAR / 2), title, font=font('segoeui.ttf', 14), fill=look.soft, anchor='lm')
    cx, cy = w - 24, BAR // 2
    d.line((cx - 5, cy - 5, cx + 5, cy + 5), fill=look.soft); d.line((cx - 5, cy + 5, cx + 5, cy - 5), fill=look.soft)
    d.rectangle((cx - 47, cy - 5, cx - 37, cy + 5), outline=look.soft); d.line((cx - 89, cy, cx - 79, cy), fill=look.soft)
    d.line((0, BAR, w, BAR), fill=look.edge)
    return img, d


def rounded(img, pic, x, y, r=10):
    mask = Image.new('L', (pic.width * 4, pic.height * 4), 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, pic.width * 4 - 1, pic.height * 4 - 1), r * 4 * S, fill=255)
    img.paste(pic, (int(x) * S, int(y) * S), mask.resize(pic.size, Image.LANCZOS))


def notes(w, h, look):
    img, d = frame('Trip plan', w, h, look)
    y = BAR + 26
    d.text((34, y), 'Trip plan', font=font('segoeuib.ttf', 30), fill=look.ink); y += 58
    for head, lines in (('Friday', ('Train at 9:40, seats 12 and 13', 'Drop the bags, then the market')), ('Saturday', ('Bamboo grove before 8', 'Tea house at 2, table for four', 'Lanterns along the river')), ('Sunday', ('Pancakes, then the train home',))):
        d.text((34, y), head, font=font('seguisb.ttf', 18), fill=oklch(0.76 if look.dark else 0.52, 0.13, 255)); y += 32
        for ln in lines:
            done = head == 'Friday'
            box = (36, y + 4, 52, y + 20)
            d.rounded_rectangle(box, 4, fill=oklch(0.6, 0.15, 255) if done else None, outline=None if done else look.soft)
            if done: d.line(((40, y + 12), (43, y + 16), (49, y + 8)), fill='white', width=2)
            d.text((64, y), ln, font=font('segoeui.ttf', 17), fill=look.soft if done else look.ink); y += 31
        y += 12
    return img


def page(w, h, look):
    img, d = frame('Kyoto in three days', w, h, look)
    d.rectangle((0, BAR + 1, w, BAR + 45), fill=look.raised)
    d.rounded_rectangle((76, BAR + 8, w - 60, BAR + 37), 14, fill=look.surface, outline=look.edge)
    d.text((94, BAR + 22), 'example.com/kyoto', font=font('segoeui.ttf', 14), fill=look.soft, anchor='lm')
    for x, way in ((26, -1), (52, 1)): d.line(((x - 4 * way, BAR + 16), (x + 4 * way, BAR + 22), (x - 4 * way, BAR + 28)), fill=look.soft, width=2)
    y = BAR + 66
    pic = hills(w - 64, int((w - 64) * 0.36), 20)
    rounded(img, pic, 32, y, 12); y += pic.height // S + 20
    d.text((32, y), 'Kyoto in three days', font=font('segoeuib.ttf', 29), fill=look.ink); y += 50
    words = 'Start early. The bamboo grove is empty before eight, and the light comes in low between the stems. Walk down to the river after that and have breakfast by the bridge. Leave the temples on the hill for the evening, when the lanterns are lit and most of the buses have gone. On the second day take the small train up the valley. Sit on the left for the bridges, and get off one stop early to walk the last part along the water. The tea house at the end opens at two and closes when the cakes run out. Keep the third day free. Go back to the place you liked best, or find the market behind the old station, where the cooks buy their fish and a bowl of noodles is eaten standing up.'.split()
    f = font('segoeui.ttf', 17); line = ''
    for word in words + ['']:
        if word and d.textlength(line + ' ' + word, font=f) < w - 68: line = (line + ' ' + word).strip(); continue
        if y > h - 30: break
        d.text((32, y), line, font=f, fill=look.ink); y += 28; line = word
    return img


def photos(w, h, look):
    img, d = frame('Saturday', w, h, look)
    d.text((24, BAR + 16), 'Saturday', font=font('seguisb.ttf', 21), fill=look.ink)
    gap, x0, y0 = 10, 24, BAR + 58
    cw = (w - 2 * x0 - 2 * gap) // 3; ch = (h - y0 - 24 - gap) // 2
    for i, hue in enumerate((300, 25, 150, 230, 60, 340)):
        rounded(img, hills(cw, ch, hue, i != 2), x0 + (i % 3) * (cw + gap), y0 + (i // 3) * (ch + gap), 8)
    return img


FRAMES = 30


def video(w, h, look):
    """A drive at night, in a loop: lane marks and lamps come nearer."""
    out = []
    for n in range(FRAMES):
        t = n / FRAMES
        img, _ = frame('Night drive', w, h, look)
        vw, vh, s = w, h - BAR - 1, 2
        sky = Image.new('RGB', (vw * s, vh * s))
        d = ImageDraw.Draw(sky)
        hz = vh * s * 0.52
        for y in range(vh * s):
            u = min(1, y / hz)
            d.line((0, y, vw * s, y), fill=oklch(0.17 + 0.30 * u ** 2, 0.06 + 0.08 * u, 285 + 60 * u) if y < hz else oklch(0.17, 0.02, 280))
        cx = vw * s / 2
        for i, (bx, bw, bh) in enumerate(((0.05, 0.10, 0.20), (0.16, 0.07, 0.30), (0.24, 0.09, 0.16), (0.68, 0.08, 0.24), (0.77, 0.10, 0.33), (0.89, 0.09, 0.19))):
            x0, y0 = bx * vw * s, hz - bh * vh * s
            d.rectangle((x0, y0, x0 + bw * vw * s, hz), fill=oklch(0.20, 0.04, 285))
            for r in range(int(bh * 26)):
                for q in range(4):
                    if (r * 7 + q * 3 + i) % 5 < 2: d.rectangle((x0 + (q + 0.6) * bw * vw * s / 5, y0 + 10 + r * 16, x0 + (q + 0.6) * bw * vw * s / 5 + 7, y0 + 17 + r * 16), fill=oklch(0.80, 0.12, 80))
        road = vh * s - hz
        d.polygon(((cx - 12, hz), (cx + 12, hz), (vw * s * 1.02, vh * s), (-vw * s * 0.02, vh * s)), fill=oklch(0.25, 0.015, 280))
        for i in range(7):
            z0, z1 = 7 - (i + t), 7 - (i + t + 0.45)          # how far off, the far end first
            if z1 <= 0.25: z1 = 0.25
            if z0 <= z1: continue
            a, b = 0.55 / z0, 0.55 / z1
            ya, yb = hz + road * a, hz + road * b
            d.polygon(((cx - 11 * a * s, ya), (cx + 11 * a * s, ya), (cx + 11 * b * s, yb), (cx - 11 * b * s, yb)), fill=oklch(0.88, 0.08, 95))
        for i in range(7):
            z = 7 - (i + t)
            if z < 0.35: continue
            a = 0.55 / z
            for side in (-1, 1):
                x = cx + side * vw * s * 0.62 * a + side * 14; top = hz - road * 0.95 * a; r = max(2, 15 * a * s)
                d.line((x, hz + road * a * 0.72, x, top), fill=oklch(0.34, 0.02, 280), width=max(1, int(5 * a * s)))
                d.ellipse((x - r, top - r, x + r, top + r), fill=oklch(0.90, 0.11, 75))
        img.paste(sky.resize((vw * S, vh * S), Image.LANCZOS), (0, (BAR + 1) * S))
        d = Pen(img)
        y = h - 24
        d.rounded_rectangle((20, y, w - 20, y + 4), 2, fill=(255, 255, 255, 70))
        d.rounded_rectangle((20, y, 20 + (w - 40) * 0.38, y + 4), 2, fill=(255, 255, 255, 235))
        out.append(img)
    return out


def chat(w, h, look):
    img, d = frame('Weekend', w, h, look)
    y, f = BAR + 14, font('segoeui.ttf', 16)
    for mine, text in ((False, 'Who has the tickets?'), (True, 'Me! Printed and in my bag'), (False, 'You are a star'), (False, 'Meet at the clock at 9:15?'), (True, 'See you there')):
        tw = int(d.textlength(text, font=f)) + 28
        x = w - 22 - tw if mine else 22
        d.rounded_rectangle((x, y, x + tw, y + 38), 17, fill=oklch(0.52, 0.17, 255) if mine else look.raised)
        d.text((x + 14, y + 19), text, font=f, fill='white' if mine else look.ink, anchor='lm'); y += 48
    d.rounded_rectangle((20, h - 56, w - 20, h - 18), 18, outline=look.edge, fill=look.raised)
    d.text((38, h - 37), 'Message', font=f, fill=look.soft, anchor='lm')
    return img


def budget(w, h, look):
    img, d = frame('Budget', w, h, look)
    cols, rows, y0 = 5, 11, BAR + 1
    cw, ch = w / cols, (h - y0) / rows
    names = ('Rent', 'Travel', 'Tools', 'Food', 'Phone', 'Office', 'Print', 'Post', 'Other', 'Total')
    d.rectangle((0, y0, w, y0 + ch), fill=look.raised)
    for r in range(rows):
        d.line((0, y0 + r * ch, w, y0 + r * ch), fill=look.edge)
        for c in range(cols):
            text = ('', 'Jan', 'Feb', 'Mar', 'Apr')[c] if r == 0 else names[r - 1] if c == 0 else f'{(r * 137 + c * 61) % 900 + 40}'
            bold = r in (0, rows - 1) or c == 0
            d.text((c * cw + 14, y0 + (r + 0.5) * ch), text, font=font('seguisb.ttf' if bold else 'segoeui.ttf', 15), fill=look.ink, anchor='lm')
    for c in range(1, cols): d.line((c * cw, y0, c * cw, h), fill=look.edge)
    return img


def inbox(w, h, look):
    img, d = frame('Inbox', w, h, look)
    y = BAR + 8
    for i, (who, what) in enumerate((('Sam', 'Photos from Saturday'), ('Print shop', 'Your order is ready'), ('Robin', 'Notes from the call'), ('Library', 'Two books are due'), ('Ari', 'Lunch on Tuesday?'), ('Bike club', 'Sunday route'))):
        d.ellipse((20, y + 12, 54, y + 46), fill=oklch(0.70, 0.12, i * 60 + 20))
        d.text((37, y + 29), who[0], font=font('seguisb.ttf', 16), fill='white', anchor='mm')
        d.text((70, y + 10), who, font=font('seguisb.ttf', 16), fill=look.ink); d.text((70, y + 32), what, font=font('segoeui.ttf', 15), fill=look.soft)
        y += 62; d.line((20, y, w - 20, y), fill=look.edge)
    return img


def icon(glyph, hue):
    s = 4
    img = Image.new('RGBA', (64 * s, 64 * s), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    d.rounded_rectangle((3 * s, 3 * s, 61 * s, 61 * s), 14 * s, fill=oklch(0.62, 0.16, hue))
    d.text((32 * s, 32 * s), glyph, font=capture.font('SegoeIcons.ttf', 34 * s), fill='white', anchor='mm')
    return img.resize((64, 64), Image.LANCZOS)


# last used first; the desktop it's on; where it is; the picture it needs for half the screen
WINDOWS = [
    ('Notes', 'Trip plan', notes, '\ue70b', 85, 0, (90, 70, 640, 640), True),
    ('Browser', 'Kyoto in three days', page, '\ue774', 255, 0, (330, 40, 1130, 690), True),
    ('Photos', 'Saturday', photos, '\ue8b9', 330, 0, (480, 110, 1220, 600), False),
    ('Player', 'Night drive', video, '\ue768', 25, 0, (250, 90, 1050, 580), False),
    ('Chat', 'Weekend', chat, '\ue8bd', 150, 0, (800, 190, 1210, 640), False),
    ('Sheets', 'Budget', budget, '\ue80a', 160, 1, (80, 60, 860, 560), False),
    ('Mail', 'Inbox', inbox, '\ue715', 235, 1, (720, 130, 1200, 670), False),
]


def build(theme):
    look = Look(theme == 'dark')
    here = WORK / theme
    here.mkdir(parents=True, exist_ok=True)
    count = 0

    def raw(img):
        nonlocal count
        count += 1
        img = img.convert('RGBA'); r, g, b, a = img.split()
        img = Image.merge('RGBA', [ImageChops.multiply(x, a) for x in (r, g, b)] + [a])
        path = here / f'{count}.bgra'
        path.write_bytes(img.tobytes('raw', 'BGRA'))
        return [str(path), img.width, img.height]

    back = capture.gradient((0.42, 0.11, 285), (0.46, 0.10, 205)) if look.dark else capture.gradient((0.80, 0.09, 265), (0.84, 0.09, 175))
    windows = []
    for app, title, draw, glyph, hue, desk, r, halved in WINDOWS:
        pics = draw(r[2] - r[0], r[3] - r[1], look)
        windows.append({'App': app, 'Title': title, 'Desk': desk, 'Rect': r, 'Icon': raw(icon(glyph, hue)), 'Pics': [raw(p) for p in (pics if isinstance(pics, list) else [pics])],
                        'Half': raw(draw(W // 2, WORKAREA, look)) if halved else None})
    layout = {'W': W, 'H': H, 'Dpi': round(K * 96), 'Work': WORKAREA, 'Backdrop': raw(back), 'Windows': windows}
    (WORK / f'{theme}.json').write_text(json.dumps(layout))
    frames_dir = here / 'frames'
    env = dict(os.environ, ISOLA_HOME=str(WORK / 'home'))   # never your own data
    r = subprocess.run([str(EXE), '--switch-reel', str(frames_dir), str(WORK / f'{theme}.json')], capture_output=True, text=True, env=env)
    print((r.stdout.strip().splitlines() or [''])[-1])
    if r.returncode != 0: sys.exit((r.stdout + r.stderr)[-2000:])
    kept, durs, n = [], [], 0
    for f in sorted(frames_dir.glob('f*.png')):
        img = Image.open(f).convert('RGB').resize((OUT_W, round(H * OUT_W / W)), Image.LANCZOS)
        n += 1
        if kept and ImageChops.difference(img, kept[-1]).getbbox() is None:   # a run of identical frames becomes one longer frame
            durs[-1] += 1000 / 30; continue
        kept.append(img); durs.append(1000 / 30)
    dst = ROOT / 'assets' / 'readme' / f'switcher-{theme}.webp'
    kept[0].save(dst, save_all=True, append_images=kept[1:], duration=[round(d) for d in durs], loop=0, quality=80, method=6)
    print(f'{n} frames -> {len(kept)} kept, {dst.stat().st_size // 1024} KB -> {dst.name}')


if __name__ == '__main__':
    for t in sys.argv[1:] or ['dark', 'light']: build(t)
