"""The README's capture-mode animation, dark and light.

Capture mode freezes whatever is on the screen, so a solid backdrop would leave it nothing to capture. This draws a
made-up desktop instead (a window with a launch plan, a chart and an invented email address), has the tests' runner
drive a real capture overlay over it frame by frame (tests/CaptureReel.cs: its own mouse handlers, clicks on its own
bars, drags and typing; nothing is shown and no input is sent), then adds the pointer (Windows' own cursors, the
one the overlay would show), click rings, the shutter flash and the recording's frame and bar, and writes WebPs.

    python tools\\readme-media\\capture.py            # both, into assets/readme/capture-{dark,light}.webp
    python tools\\readme-media\\capture.py dark
"""
import ctypes, json, math, pathlib, subprocess, sys
from ctypes import wintypes as wt
from PIL import Image, ImageChops, ImageDraw, ImageFont

ROOT = pathlib.Path(__file__).resolve().parents[2]
WORK = pathlib.Path(__file__).resolve().parent / '.work' / 'capture'
OUT_W = 760
W, H, DPI = 1280, 800, 120
K = DPI / 96
FONTS = pathlib.Path(r'C:\Windows\Fonts')


def font(name, size):
    return ImageFont.truetype(str(FONTS / name), int(size))


def oklch(l, c, h):
    """OKLCH to an sRGB tuple (clipped)."""
    a, b = c * math.cos(math.radians(h)), c * math.sin(math.radians(h))
    l_ = l + 0.3963377774 * a + 0.2158037573 * b
    m_ = l - 0.1055613458 * a - 0.0638541728 * b
    s_ = l - 0.0894841775 * a - 1.2914855480 * b
    L, M, S = l_ ** 3, m_ ** 3, s_ ** 3
    rgb = (4.0767416621 * L - 3.3077115913 * M + 0.2309699292 * S,
           -1.2684380046 * L + 2.6097574011 * M - 0.3413193965 * S,
           -0.0041960863 * L - 0.7034186147 * M + 1.7076147010 * S)
    def enc(x):
        x = min(max(x, 0.0), 1.0)
        return round(255 * (12.92 * x if x <= 0.0031308 else 1.055 * x ** (1 / 2.4) - 0.055))
    return tuple(enc(x) for x in rgb)


def gradient(c0, c1):
    """A diagonal wallpaper from c0 (top left) to c1 (bottom right), interpolated in OKLCH so it stays vivid."""
    steps = 256
    strip = Image.new('RGB', (steps, 1))
    for i in range(steps):
        t = i / (steps - 1)
        strip.putpixel((i, 0), oklch(*(c0[j] + (c1[j] - c0[j]) * t for j in range(3))))
    big = strip.resize((W + H, 1), Image.BICUBIC)
    img = Image.new('RGB', (W, H))
    px = big.load()
    out = img.load()
    for y in range(H):
        for x in range(W):
            out[x, y] = px[x + y, 0]
    return img


def desktop(theme):
    dark = theme == 'dark'
    img = gradient((0.30, 0.09, 285), (0.34, 0.08, 205)) if dark else gradient((0.92, 0.05, 260), (0.93, 0.05, 170))
    d = ImageDraw.Draw(img, 'RGBA')
    win = (170, 190, 1110, 760)
    surface = oklch(0.23, 0.01, 270) if dark else (255, 255, 255)
    raised = oklch(0.28, 0.012, 270) if dark else oklch(0.975, 0.004, 260)
    ink = (236, 238, 242) if dark else (31, 35, 40)
    soft = (236, 238, 242, 150) if dark else (31, 35, 40, 150)
    edge = (255, 255, 255, 28) if dark else (0, 0, 0, 30)
    # the window, its shadow, title bar and caption buttons
    for i in range(14, 0, -2):
        d.rounded_rectangle((win[0] - i, win[1] - i + 8, win[2] + i, win[3] + i + 8), 14 + i, fill=(0, 0, 0, 6 if dark else 4))
    d.rounded_rectangle(win, 12, fill=surface, outline=edge)
    d.text((win[0] + 20, win[1] + 13), 'Launch plan', font=font('segoeui.ttf', 15), fill=soft)
    cx = win[2] - 26
    for glyph in ('x', 'box', '-'):
        if glyph == 'x':
            d.line((cx - 5, win[1] + 16, cx + 5, win[1] + 26), fill=soft, width=1); d.line((cx - 5, win[1] + 26, cx + 5, win[1] + 16), fill=soft, width=1)
        elif glyph == 'box':
            d.rectangle((cx - 5, win[1] + 16, cx + 5, win[1] + 26), outline=soft)
        else:
            d.line((cx - 5, win[1] + 21, cx + 5, win[1] + 21), fill=soft)
        cx -= 46
    d.line((win[0], win[1] + 42, win[2], win[1] + 42), fill=edge)

    # the left column: a heading, a paragraph, a figure and an owner's address
    x0 = win[0] + 34
    d.text((x0, 262), 'Spring launch', font=font('segoeuib.ttf', 32), fill=ink)
    body = font('segoeui.ttf', 19)
    lines = ['Ship the beta to 200 testers on May 12.', 'Collect feedback for two weeks, then fix', 'the five issues people hit most often.']
    y = 322
    para_box = [x0, y, x0, y]
    for ln in lines:
        d.text((x0, y), ln, font=body, fill=ink)
        para_box[2] = max(para_box[2], x0 + int(d.textlength(ln, font=body)))
        y += 30
    para_box[3] = y - 4
    bold = font('seguisb.ttf', 20)
    note = 'Signups this week: 1,240'
    d.text((x0, 440), note, font=bold, fill=ink)
    note_end = x0 + int(d.textlength(note, font=bold))
    small = font('segoeui.ttf', 17)
    d.text((x0, 640), 'Owner: ', font=small, fill=soft)
    ex = x0 + int(d.textlength('Owner: ', font=small))
    addr = 'sam@example.com'
    d.text((ex, 640), addr, font=small, fill=ink)
    email = [ex, 642, ex + int(d.textlength(addr, font=small)), 664]
    d.text((x0, 672), 'Review: Friday, May 3', font=small, fill=soft)

    # the right column: a card with a bar chart, one OKLCH lightness across its colors
    card = (680, 262, 1076, 566)
    d.rounded_rectangle(card, 12, fill=raised, outline=edge)
    d.text((card[0] + 20, card[1] + 16), 'Weekly signups', font=font('seguisb.ttf', 17), fill=ink)
    vals = [0.42, 0.55, 0.48, 0.7, 0.62, 0.95]
    hues = [255, 225, 190, 150, 85, 30]
    bw, gap = 42, 18
    bx = card[0] + 28
    base = card[3] - 40
    swatch = None
    for v, h in zip(vals, hues):
        top = base - int(v * 190)
        d.rounded_rectangle((bx, top, bx + bw, base), 6, fill=oklch(0.72, 0.15, h))
        if v == max(vals): swatch = [bx + 6, top + 20, bx + bw - 6, base - 20]
        bx += bw + gap
    d.line((card[0] + 20, base + 1, card[2] - 20, base + 1), fill=edge)
    days = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat']
    bx = card[0] + 28
    for dname in days:
        d.text((bx + bw / 2, base + 16), dname, font=font('segoeui.ttf', 13), fill=soft, anchor='mm')
        bx += bw + gap
    chart = [card[0] + 14, card[1] + 50, card[2] - 14, base + 4]

    layout = {
        'W': W, 'H': H, 'Dpi': DPI, 'Window': list(win), 'Area': [win[0] + 20, win[1] + 58, win[2] - 20, win[3] - 20],
        'Chart': chart, 'Para': para_box, 'Email': email, 'Note': [note_end + 14, 452, note_end + 14, 452],
        'Swatch': swatch, 'Start': [1180, 740],
    }
    return img, layout


# ---------- Windows' own cursors, with their alpha, at this scale ----------
class ICONINFO(ctypes.Structure):
    _fields_ = [('fIcon', wt.BOOL), ('xHotspot', wt.DWORD), ('yHotspot', wt.DWORD), ('hbmMask', wt.HBITMAP), ('hbmColor', wt.HBITMAP)]


class BITMAPINFOHEADER(ctypes.Structure):
    _fields_ = [('biSize', wt.DWORD), ('biWidth', wt.LONG), ('biHeight', wt.LONG), ('biPlanes', wt.WORD), ('biBitCount', wt.WORD),
                ('biCompression', wt.DWORD), ('biSizeImage', wt.DWORD), ('biXPelsPerMeter', wt.LONG), ('biYPelsPerMeter', wt.LONG),
                ('biClrUsed', wt.DWORD), ('biClrImportant', wt.DWORD)]


_cursors = {}


def cursor(cid):
    if cid in _cursors: return _cursors[cid]
    u, g = ctypes.windll.user32, ctypes.windll.gdi32
    # handles are pointer-sized: without these, ctypes passes them as 32-bit ints and fails
    u.LoadCursorW.restype = wt.HANDLE
    g.DeleteObject.argtypes = [wt.HGDIOBJ]
    g.SelectObject.argtypes = [wt.HDC, wt.HGDIOBJ]; g.SelectObject.restype = wt.HGDIOBJ
    g.CreateCompatibleDC.restype = wt.HDC
    g.DeleteDC.argtypes = [wt.HDC]
    g.CreateDIBSection.argtypes = [wt.HDC, ctypes.c_void_p, wt.UINT, ctypes.POINTER(ctypes.c_void_p), wt.HANDLE, wt.DWORD]
    u.DrawIconEx.argtypes = [wt.HDC, ctypes.c_int, ctypes.c_int, wt.HANDLE, ctypes.c_int, ctypes.c_int, wt.UINT, wt.HBRUSH, wt.UINT]
    h = u.LoadCursorW(None, ctypes.c_void_p(cid))
    size = int(round(32 * K))
    info = ICONINFO(); u.GetIconInfo(wt.HANDLE(h), ctypes.byref(info))
    for bm in (info.hbmMask, info.hbmColor):
        if bm: g.DeleteObject(bm)
    shots = []
    for bg in (0, 255):
        hdc = g.CreateCompatibleDC(None)
        bi = BITMAPINFOHEADER(ctypes.sizeof(BITMAPINFOHEADER), size, -size, 1, 32, 0, 0, 0, 0, 0, 0)
        bits = ctypes.c_void_p()
        g.CreateDIBSection.restype = wt.HBITMAP
        dib = g.CreateDIBSection(hdc, ctypes.byref(bi), 0, ctypes.byref(bits), None, 0)
        old = g.SelectObject(hdc, dib)
        ctypes.memset(bits, bg, size * size * 4)
        u.DrawIconEx(hdc, 0, 0, wt.HANDLE(h), size, size, 0, None, 3)
        shots.append(Image.frombuffer('RGBA', (size, size), ctypes.string_at(bits, size * size * 4), 'raw', 'BGRA', 0, 1).convert('RGB'))
        g.SelectObject(hdc, old); g.DeleteObject(dib); g.DeleteDC(hdc)
    black, white = shots
    # on black and on white: what differs is how see-through it is
    diff = ImageChops.subtract(white, black).convert('L')
    alpha = diff.point(lambda v: 255 - v)
    rgba = black.convert('RGBA')
    bp = black.load(); ap = alpha.load(); out = rgba.load()
    for y in range(size):
        for x in range(size):
            a = ap[x, y]
            if a == 0: out[x, y] = (0, 0, 0, 0); continue
            r, gg, b = bp[x, y]
            out[x, y] = (min(255, r * 255 // a), min(255, gg * 255 // a), min(255, b * 255 // a), a)
    hot = (int(round(info.xHotspot * size / 32)), int(round(info.yHotspot * size / 32)))
    _cursors[cid] = (rgba, hot)
    return _cursors[cid]


def ring(img, x, y, t, light):
    """A click: a ring that grows and fades over a quarter second."""
    if t >= 1: return
    over = Image.new('RGBA', img.size, (0, 0, 0, 0))
    d = ImageDraw.Draw(over)
    r = (8 + 20 * (1 - (1 - t) ** 3)) * K
    a = int(170 * (1 - t))
    col = (255, 255, 255, a) if not light else (40, 60, 90, a)
    d.ellipse((x - r, y - r, x + r, y + r), outline=col, width=max(2, int(2 * K)))
    img.alpha_composite(over)


def build(theme):
    WORK.mkdir(parents=True, exist_ok=True)
    frames_dir = WORK / theme
    back, layout = desktop(theme)
    raw = WORK / f'{theme}.bgra'
    raw.write_bytes(back.convert('RGBA').tobytes('raw', 'BGRA'))
    layout['Backdrop'] = str(raw)
    (WORK / f'{theme}.json').write_text(json.dumps(layout))
    r = subprocess.run(['dotnet', 'run', '-c', 'Release', '--', '--capture-reel', str(frames_dir), str(WORK / f'{theme}.json')],
                       cwd=ROOT / 'tests', capture_output=True, text=True)
    print(r.stdout.strip().splitlines()[-1] if r.stdout.strip() else r.stderr[-2000:])
    if r.returncode != 0: sys.exit(r.stderr[-2000:])
    rec = json.loads((frames_dir / 'rec.json').read_text())
    pw, ph = rec['pill'][2] - rec['pill'][0], rec['pill'][3] - rec['pill'][1]
    pills = {s: Image.frombytes('RGBA', (pw, ph), (frames_dir / f'pill{s}.bgra').read_bytes(), 'raw', 'BGRA') for s in range(5)}
    back = back.convert('RGBA')
    rows = [ln.split() for ln in (frames_dir / 'frames.txt').read_text().splitlines()]
    clicks = []   # (frame, x, y)
    out = []
    fps = rec['fps']
    for i, x, y, cid, click, phase in rows:
        i, x, y, cid = int(i), int(x), int(y), int(cid)
        if phase == 'overlay':
            f = Image.open(frames_dir / f'f{i:04d}.png').convert('RGBA')
        else:
            f = back.copy()
            if phase.startswith('rec:'):
                s = int(phase[4:])
                d = ImageDraw.Draw(f)
                for e in rec['edges']: d.rectangle((e[0], e[1], e[2] - 1, e[3] - 1), fill=(255, 59, 48, 255))
                p = rec['pill']
                f.alpha_composite(pills[min(s, 4)], (p[0], p[1]))
            elif phase == 'flash':
                f.alpha_composite(Image.new('RGBA', f.size, (255, 255, 255, 150)))
        if click != '-':
            clicks.append((i, x, y))
            if click == 'double': clicks.append((i + 3, x, y))
        for (ci, cx, cy) in clicks:
            if ci <= i: ring(f, cx, cy, (i - ci) / (0.28 * fps), theme == 'light')
        cur, (hx, hy) = cursor(cid if phase == 'overlay' else 32512)
        f.alpha_composite(cur, (x - hx, y - hy))
        out.append(f.convert('RGB').resize((OUT_W, round(H * OUT_W / W)), Image.LANCZOS))
    kept, durs = [], []
    for f in out:   # a run of identical frames becomes one longer frame
        if kept and ImageChops.difference(f, kept[-1]).getbbox() is None:
            durs[-1] += 1000 / fps; continue
        kept.append(f); durs.append(1000 / fps)
    dst = ROOT / 'assets' / 'readme' / f'capture-{theme}.webp'
    kept[0].save(dst, save_all=True, append_images=kept[1:], duration=[int(d) for d in durs], loop=0, quality=82, method=6)
    print(f'{len(out)} frames -> {len(kept)} kept, {dst.stat().st_size // 1024} KB -> {dst}')
    return kept


if __name__ == '__main__':
    themes = sys.argv[1:] or ['dark', 'light']
    for t in themes: build(t)
