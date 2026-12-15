"""
The Store trailer, cut to the music: the island's takes (tests --trailer: the real island driven by a pointer and keys,
off screen), laid over the desktop or a game through a camera that can push in on the island and stay sharp (the
takes are drawn at 4 pixels to the DIP), with captions that arrive word by word on the beat, a Bento grid of the
features, and the logo with the Microsoft Store badge.

  python edit.py <work dir> <out.mp4> [--scale 0.5] [--from S --to S] [--png 12.5,30] [--encoder x264] [--variant A]

<work dir> holds takes4/<scene>, the wallpaper's recording (wallpaper.mp4), cs2/cs2-clip.mp4, music/<track>.mp3 and
brand/ (store-badge as badge.png). Nothing here ships: the trailer goes to Partner Center.
"""
import argparse, csv, ctypes, ctypes.wintypes as wt, json, math, os, subprocess, sys
import numpy as np, cv2
from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
FPS = 60
SCREEN_W, SCREEN_H = 1920, 1080          # the screen, in DIPs
WIN_X, WIN_W, WIN_H = 260, 1400, 760     # the island's window
GLASS_BLUR_DIP = 15                      # Windows' backdrop blur, in DIPs

# ---- the music: Night Terrors (Arulo, Mixkit), from 44.861 s; its drop is the trailer's beat 32 (0:14.86) ----
SONG_START = 44.861
BEAT = 0.464399
DROP_BEAT = 32
LENGTH = 60.0


def bt(beat):
    """A beat's time in the trailer."""
    return beat * BEAT


def ease(t):
    t = min(max(t, 0.0), 1.0)
    return 4 * t ** 3 if t < 0.5 else 1 - (-2 * t + 2) ** 3 / 2


def out_expo(t):
    t = min(max(t, 0.0), 1.0)
    return 1 - 2 ** (-10 * t) if t < 1 else 1.0


# ---- sources -------------------------------------------------------------------------------------------------

class Take:
    def __init__(self, work, name):
        self.dir = os.path.join(work, 'takes4', name)
        meta = json.load(open(os.path.join(self.dir, 'take.json')))
        self.s = meta['scale']
        self.w, self.h = int(WIN_W * self.s), int(WIN_H * self.s)
        self.rows = list(csv.DictReader(open(os.path.join(self.dir, 'frames.tsv')), delimiter='\t'))
        self.n = len(self.rows)
        self.at = None

    def open(self, frame):
        frame = max(0, min(frame, self.n - 1))
        t = f'{frame / FPS:.5f}'
        # two threads per decoder: by default each core holds a frame of its own, and a frame here is 68 MB
        self.isl = subprocess.Popen(['ffmpeg', '-v', 'error', '-threads', '2', '-ss', t, '-i', os.path.join(self.dir, 'island.mkv'), '-f', 'rawvideo', '-pix_fmt', 'bgra', '-'], stdout=subprocess.PIPE)
        self.gl = subprocess.Popen(['ffmpeg', '-v', 'error', '-threads', '2', '-ss', t, '-i', os.path.join(self.dir, 'glass.mkv'), '-f', 'rawvideo', '-pix_fmt', 'gray', '-'], stdout=subprocess.PIPE)
        self.at = frame
        self.last = None

    def get(self, frame):
        """The frame's island (premultiplied BGRA) and glass mask. Frames only move forward within a shot; past the end the
        last one holds."""
        frame = max(0, min(frame, self.n - 1))
        if self.at is None or frame < self.at or frame > self.at + 120:
            self.close(); self.open(frame)
        while self.at <= frame:
            a = self.isl.stdout.read(self.w * self.h * 4); g = self.gl.stdout.read(self.w * self.h)
            if len(a) < self.w * self.h * 4: self.at = frame + 1; break
            self.last = (np.frombuffer(a, np.uint8).reshape(self.h, self.w, 4), np.frombuffer(g, np.uint8).reshape(self.h, self.w), self.rows[min(self.at, self.n - 1)])
            self.at += 1
        return self.last

    def close(self):
        for p in (getattr(self, 'isl', None), getattr(self, 'gl', None)):
            if p: p.kill()
        self.at = None


class Video:
    """A 4K video (the wallpaper's recording, the game), read forward from a time; it loops."""
    def __init__(self, path, vf=None):
        self.path, self.vf = path, vf
        self.p = None; self.t0 = None; self.n = 0; self.frame = None

    def at(self, t):
        want = int(round(t * FPS))
        if self.p is None or want < self.n or want > self.n + 90:
            if self.p: self.p.kill()
            args = ['ffmpeg', '-v', 'error', '-threads', '2', '-stream_loop', '-1', '-ss', f'{want / FPS:.4f}', '-i', self.path]
            if self.vf: args += ['-vf', self.vf]
            self.p = subprocess.Popen(args + ['-f', 'rawvideo', '-pix_fmt', 'bgr24', '-'], stdout=subprocess.PIPE)
            self.n = want; self.frame = None
        while self.n <= want or self.frame is None:
            b = self.p.stdout.read(3840 * 2160 * 3)
            if len(b) < 3840 * 2160 * 3: break
            self.frame = np.frombuffer(b, np.uint8).reshape(2160, 3840, 3)
            self.n += 1
        return self.frame


def wallpaper_vf(zoom=1.35, fx=0.5, fy=1.0):
    # Wallpaper Engine's pop-out: its title bar is the recording's top 34 px; zoomed so its colors sit behind the island
    sx, sy, sw, sh = 30, 34, 3780, 2126
    cw, ch = round(sw / zoom / 2) * 2, round(sh / zoom / 2) * 2
    return f'crop={cw}:{ch}:{sx + round(fx * (sw - cw))}:{sy + round(fy * (sh - ch))},scale=3840:2160:flags=lanczos'


# ---- Windows' pointer, as Windows draws it --------------------------------------------------------------------

class ICONINFO(ctypes.Structure):
    _fields_ = [('fIcon', wt.BOOL), ('xHotspot', wt.DWORD), ('yHotspot', wt.DWORD), ('hbmMask', wt.HBITMAP), ('hbmColor', wt.HBITMAP)]

_cur = {}
CURSOR_IDS = {'Arrow': 32512, 'Hand': 32649, 'IBeam': 32513, 'SizeWE': 32644, 'SizeNS': 32645, 'SizeAll': 32646, 'Cross': 32515}

def cursor(kind, size=128):
    key = (kind, size)
    if key in _cur: return _cur[key]
    u, g = ctypes.windll.user32, ctypes.windll.gdi32
    u.LoadImageW.restype = wt.HANDLE
    u.LoadImageW.argtypes = [wt.HINSTANCE, ctypes.c_void_p, wt.UINT, ctypes.c_int, ctypes.c_int, wt.UINT]
    g.CreateCompatibleDC.restype = wt.HDC
    g.CreateDIBSection.restype = wt.HBITMAP
    g.CreateDIBSection.argtypes = [wt.HDC, ctypes.c_void_p, wt.UINT, ctypes.POINTER(ctypes.c_void_p), wt.HANDLE, wt.DWORD]
    g.SelectObject.argtypes = [wt.HDC, wt.HGDIOBJ]; g.SelectObject.restype = wt.HGDIOBJ
    g.DeleteObject.argtypes = [wt.HGDIOBJ]; g.DeleteDC.argtypes = [wt.HDC]
    u.DrawIconEx.argtypes = [wt.HDC, ctypes.c_int, ctypes.c_int, wt.HANDLE, ctypes.c_int, ctypes.c_int, wt.UINT, wt.HBRUSH, wt.UINT]
    u.GetIconInfo.argtypes = [wt.HANDLE, ctypes.POINTER(ICONINFO)]
    h = u.LoadImageW(None, ctypes.c_void_p(kind if isinstance(kind, int) else CURSOR_IDS.get(kind, 32512)), 2, size, size, 0x8000)
    info = ICONINFO(); u.GetIconInfo(h, ctypes.byref(info))
    hot = (info.xHotspot, info.yHotspot)
    for bm in (info.hbmMask, info.hbmColor):
        if bm: g.DeleteObject(bm)
    class BMI(ctypes.Structure):
        _fields_ = [('biSize', wt.DWORD), ('biWidth', ctypes.c_long), ('biHeight', ctypes.c_long), ('biPlanes', wt.WORD), ('biBitCount', wt.WORD),
                    ('biCompression', wt.DWORD), ('biSizeImage', wt.DWORD), ('a', ctypes.c_long), ('b', ctypes.c_long), ('c', wt.DWORD), ('d', wt.DWORD)]
    shots = []
    for bg in (0, 255):
        hdc = g.CreateCompatibleDC(None)
        bi = BMI(ctypes.sizeof(BMI), size, -size, 1, 32, 0, 0, 0, 0, 0, 0)
        bits = ctypes.c_void_p()
        dib = g.CreateDIBSection(hdc, ctypes.byref(bi), 0, ctypes.byref(bits), None, 0)
        old = g.SelectObject(hdc, dib)
        ctypes.memset(bits, bg, size * size * 4)
        u.DrawIconEx(hdc, 0, 0, h, size, size, 0, None, 3)
        shots.append(np.frombuffer(ctypes.string_at(bits, size * size * 4), np.uint8).reshape(size, size, 4)[..., :3].astype(np.float32))
        g.SelectObject(hdc, old); g.DeleteObject(dib); g.DeleteDC(hdc)
    black, white = shots
    a = 1 - (white - black).mean(-1, keepdims=True) / 255
    _cur[key] = (black, a, hot, size)
    return _cur[key]


def over(dst, color_pm, alpha, x, y):
    h, w = alpha.shape[:2]
    x0, y0, x1, y1 = max(0, x), max(0, y), min(dst.shape[1], x + w), min(dst.shape[0], y + h)
    if x0 >= x1 or y0 >= y1: return
    sx, sy = x0 - x, y0 - y
    a = alpha[sy:sy + y1 - y0, sx:sx + x1 - x0]
    dst[y0:y1, x0:x1] = color_pm[sy:sy + y1 - y0, sx:sx + x1 - x0] + dst[y0:y1, x0:x1] * (1 - a)


# ---- the camera ------------------------------------------------------------------------------------------------

class Frame:
    def __init__(self, ow, oh):
        self.ow, self.oh = ow, oh
        self.k = ow / SCREEN_W     # output pixels per DIP at zoom 1


def draw_pointer(out, x0, y0, ppd, x, y, kind):
    """Windows' pointer at 200% (32 DIPs) at screen point x, y (DIPs), drawn at the camera's scale."""
    size = 128
    col, al, (hx, hy), _ = cursor(kind, size)
    k = (32 * ppd) / size
    if abs(k - 1) > 0.01:
        col = cv2.resize(col, None, fx=k, fy=k, interpolation=cv2.INTER_AREA if k < 1 else cv2.INTER_CUBIC)
        al = cv2.resize(al, None, fx=k, fy=k, interpolation=cv2.INTER_AREA if k < 1 else cv2.INTER_CUBIC)
        if al.ndim == 2: al = al[..., None]
    over(out, col, al, int(round((x - x0) * ppd - hx * k)), int(round((y - y0) * ppd - hy * k)))


def compose(F, desk4k, take_frame, cam, pointer=True, desk_blur=0.0, desk_dim=1.0, clamp=True, pointer_at=None):
    """One frame through the camera: cam = (cx, cy, zoom), the screen point (DIPs) at the middle of the picture."""
    cx, cy, z = cam
    ppd = F.k * z
    x0, y0 = cx - F.ow / ppd / 2, cy - F.oh / ppd / 2
    # never past the screen's edges: the island hangs from the top of the screen, so nothing shows above it
    if clamp: x0 = min(max(x0, 0), SCREEN_W - F.ow / ppd); y0 = min(max(y0, 0), SCREEN_H - F.oh / ppd)
    # the desktop (2 px to the DIP)
    m = np.float32([[ppd / 2, 0, -x0 * ppd], [0, ppd / 2, -y0 * ppd]])
    desk = cv2.warpAffine(desk4k, m, (F.ow, F.oh), flags=cv2.INTER_LINEAR, borderMode=cv2.BORDER_REFLECT)
    if desk_blur > 0: desk = cv2.GaussianBlur(desk, (0, 0), desk_blur * ppd)
    out = desk.astype(np.float32) * desk_dim
    if take_frame is None:
        if pointer_at: draw_pointer(out, x0, y0, ppd, *pointer_at)
        return out
    isl, gl, row = take_frame
    s = F.take_scale
    # the island's window, scaled to the camera first (area-averaged when shrinking), then placed to the sub-pixel
    f = ppd / s
    wx, wy = (WIN_X - x0) * ppd, (0 - y0) * ppd
    W, H = int(WIN_W * ppd), int(WIN_H * ppd)
    # only the part of the window on screen
    vx0, vy0 = max(0, int(-wx)), max(0, int(-wy))
    vx1, vy1 = min(W, int(F.ow - wx) + 2), min(H, int(F.oh - wy) + 2)
    if vx1 <= vx0 or vy1 <= vy0: return out
    sx0, sy0, sx1, sy1 = int(vx0 / f), int(vy0 / f), min(isl.shape[1], int(math.ceil(vx1 / f)) + 1), min(isl.shape[0], int(math.ceil(vy1 / f)) + 1)
    src = isl[sy0:sy1, sx0:sx1]; gsrc = gl[sy0:sy1, sx0:sx1]
    if gsrc.max() == 0 and src[..., 3].max() == 0: return out
    mm = np.float32([[f, 0, wx + sx0 * f], [0, f, wy + sy0 * f]])
    if f < 1:
        # shrink with area averaging, then place
        rw, rh = max(1, int(round(src.shape[1] * f))), max(1, int(round(src.shape[0] * f)))
        src = cv2.resize(src, (rw, rh), interpolation=cv2.INTER_AREA); gsrc = cv2.resize(gsrc, (rw, rh), interpolation=cv2.INTER_AREA)
        mm = np.float32([[1, 0, wx + sx0 * f], [0, 1, wy + sy0 * f]])
    il = cv2.warpAffine(src, mm, (F.ow, F.oh), flags=cv2.INTER_LINEAR, borderMode=cv2.BORDER_CONSTANT, borderValue=0)
    g = cv2.warpAffine(gsrc, mm, (F.ow, F.oh), flags=cv2.INTER_LINEAR, borderMode=cv2.BORDER_CONSTANT, borderValue=0)
    if g.max() > 0:
        ys, xs = np.nonzero(g)
        pad = int(GLASS_BLUR_DIP * ppd * 3)
        by0, by1, bx0, bx1 = max(0, ys.min() - pad), min(F.oh, ys.max() + pad), max(0, xs.min() - pad), min(F.ow, xs.max() + pad)
        region = out[by0:by1, bx0:bx1]
        blurred = cv2.GaussianBlur(region, (0, 0), GLASS_BLUR_DIP * ppd)
        gm = g[by0:by1, bx0:bx1].astype(np.float32)[..., None] / 255
        out[by0:by1, bx0:bx1] = blurred * gm + region * (1 - gm)
    a = il[..., 3:4].astype(np.float32) / 255
    out = il[..., :3].astype(np.float32) + out * (1 - a)
    if pointer and row is not None:
        x, y = float(row['x']), float(row['y'])
        if -50 < x < SCREEN_W + 50 and -50 < y < SCREEN_H + 50:
            size = 128
            col, al, (hx, hy), _ = cursor(row['cursor'], size)
            # Windows' pointer at 200% is 64 px on a 4K screen: 32 DIPs... drawn at the camera's scale
            k = (32 * ppd) / size
            if abs(k - 1) > 0.01:
                col = cv2.resize(col, None, fx=k, fy=k, interpolation=cv2.INTER_AREA if k < 1 else cv2.INTER_CUBIC)
                al = cv2.resize(al, None, fx=k, fy=k, interpolation=cv2.INTER_AREA if k < 1 else cv2.INTER_CUBIC)
                if al.ndim == 2: al = al[..., None]
            over(out, col, al, int(round((x - x0) * ppd - hx * k)), int(round((y - y0) * ppd - hy * k)))
    return out


def cam_at(keys, beat):
    """Where the camera is at this beat, eased between its keys [(beat, cx, cy, zoom)]."""
    if beat <= keys[0][0]: return keys[0][1:]
    for a, b in zip(keys, keys[1:]):
        if beat <= b[0]:
            u = ease((beat - a[0]) / (b[0] - a[0]))
            # zoom eases in log space, so a push reads as an even push
            z = math.exp(math.log(a[3]) + (math.log(b[3]) - math.log(a[3])) * u)
            return (a[1] + (b[1] - a[1]) * u, a[2] + (b[2] - a[2]) * u, z)
    return keys[-1][1:]


# ---- type ------------------------------------------------------------------------------------------------------

FONT = r'C:\Windows\Fonts\SegUIVar.ttf'

def font(size, weight='Semibold Display'):
    f = ImageFont.truetype(FONT, int(size))
    f.set_variation_by_name(weight)
    return f


_words = {}
def word_img(text, size, weight='Semibold Display', color=(255, 255, 255)):
    key = (text, size, weight, color)
    if key in _words: return _words[key]
    f = font(size, weight)
    l, t, r, b = f.getbbox(text)
    pad = int(size * 0.35)
    im = Image.new('RGBA', (r - l + pad * 2, int(size * 1.4) + pad * 2), (0, 0, 0, 0))
    ImageDraw.Draw(im).text((pad - l, pad), text, font=f, fill=color + (255,))
    a = np.asarray(im)[..., [2, 1, 0, 3]].astype(np.float32) / 255
    _words[key] = (a, pad, f.getlength(text), f.getlength(' '))
    return _words[key]


def caption(out, F, text, t_in, t_out, t, y=0.865, size=118, weight='Semibold Display', stagger=0.07, color=(255, 255, 255)):
    """Words that arrive one after another out of a blur and a small rise, and leave together, faster."""
    if t < t_in or t > t_out + 0.2: return
    size = size * F.k / 2
    words = text.split(' ')
    imgs = [word_img(w, int(size), weight, color) for w in words]
    total = sum(i[2] for i in imgs) + imgs[0][3] * (len(words) - 1)
    x = (F.ow - total) / 2
    leave = min(1.0, max(0.0, (t - t_out) / 0.15))
    for i, (a, pad, w, space) in enumerate(imgs):
        u = out_expo((t - t_in - i * stagger) / 0.42)
        if u <= 0: x += w + space; continue
        alpha = u * (1 - leave)
        blur = (1 - u) * 10 * F.k / 2 + leave * 6 * F.k / 2
        rise = (1 - u) * 18 * F.k / 2 - leave * 10 * F.k / 2
        im = a
        if blur > 0.3: im = cv2.GaussianBlur(a, (0, 0), blur)
        px, py = int(round(x - pad)), int(round(F.oh * y - size * 0.7 - pad + rise))
        al = im[..., 3:4] * alpha
        over(out, im[..., :3] * 255 * al, al, px, py)
        x += w + space


def scrim(out, F, strength, y=0.8):
    """A soft dark wash behind a caption, so it reads over anything."""
    if strength <= 0: return
    if not hasattr(F, '_scrim'):
        yy = np.linspace(0, 1, F.oh, dtype=np.float32)[:, None]
        xx = np.linspace(-1, 1, F.ow, dtype=np.float32)[None, :]
        F._scrim = (np.clip(1 - np.abs(yy - y) / 0.26, 0, 1) ** 1.6 * (1 - 0.35 * xx * xx))[..., None]
    out *= 1 - 0.62 * strength * F._scrim


# ---- the shots -------------------------------------------------------------------------------------------------

ISLAND_TOP = (960, 175)   # the open island's middle, about


def shots(variant='A'):
    """(from beat, to beat, kind, args). Each take's key frame (a click) lands on a beat."""
    S = []
    # 0: the title over the desktop, blurred and dark
    S.append((0, 24, 'title', {}))
    # the desktop comes up; the pointer drifts to the island at rest (the click that opens it lands on the drop)
    S.append((24, 32, 'take', dict(take='music', key=(230, 32), cam=[(24, 960, 540, 1.0), (31.6, 960, 330, 1.45)])))
    # the drop: open, lyrics
    S.append((32, 40, 'take', dict(take='music', key=(230, 32), cam=[(32, 960, 330, 1.45), (33.2, 960, 220, 1.95), (40, 960, 215, 2.05)],
                                    cap=('Your music, line by line.', 34, 39.6))))
    # Next, close in on the buttons, then out to the new song
    S.append((40, 46, 'take', dict(take='music', key=(488, 42), cam=[(40, 1010, 150, 2.6), (42.4, 1010, 150, 2.6), (46, 960, 200, 1.9)])))
    # six looks, one a beat
    for i, (name, start) in enumerate([('Aurora', 90), ('Halo', 210), ('Tinted', 330), ('Graphite', 450), ('Ink', 570), ('Sea glass', 690)]):
        b0 = 46 + i
        b1 = b0 + (1 if i < 5 else 3)
        S.append((b0, b1, 'take', dict(take='themes', key=(start + 50, b0), cam=[(b0, 960, 210, 1.85), (b1, 960, 210, 1.92)],
                                        cap=(name, b0, b1 - 0.08), capstyle=dict(size=150, stagger=0.0), pointer=False)))
    # a game: the whole screen, then in on the strip
    S.append((54, 61, 'game', dict(take='strip', key=(150, 54), cam=[(54, 960, 540, 1.0), (55.5, 960, 540, 1.0), (57.5, 960, 52, 2.4), (61, 960, 50, 2.55)],
                                    cap=('Your frame rate, over any game.', 55.5, 60.8))))
    # from here each shot is placed after the last; B (montage) makes room for the tab montage by trimming a few
    b = 61
    def add(n, kind, take=None, key=None, cam=(), cap=None, **kw):
        nonlocal b
        arg = dict(kw)
        if take: arg['take'] = take
        if key: arg['key'] = (key[0], b + key[1])
        if cam: arg['cam'] = [(b + c[0],) + tuple(c[1:]) for c in cam]
        if cap: arg['cap'] = (cap[0], b + cap[1], b + min(cap[2], n - 0.2))
        S.append((b, b + n, kind, arg))
        b += n
    m = variant == 'B'
    # capture: the real overlay over a window on the desktop; an area around the chart, its best day boxed, copied
    add(12, 'capture', key=(242, 6), cam=[(0, 960, 540, 1.0), (1.4, 960, 540, 1.0), (3.4, 1080, 415, 1.3), (12, 1080, 415, 1.36)],
        cap=('Capture any part of the screen.', 3.4, 11.6))
    # a call: the pill, then muted with a click
    add(3, 'take', 'call', key=(60, 0), cam=[(0, 960, 60, 2.4), (3, 960, 60, 2.5)])
    add(5, 'take', 'call', key=(309, 2), cam=[(0, 960, 150, 1.9), (5, 960, 160, 2.0)], cap=('Mute any call from the top.', 0.2, 4.8))
    # an AI agent asks; Allow
    n = 6 if m else 8
    add(n, 'take', 'agent', key=(211, 2), cam=[(0, 960, 70, 2.5), (n / 2, 960, 70, 2.5), (n, 960, 70, 2.3)], cap=('Answer your AI agent in place.', 0.5, n - 0.2))
    # a link, pasted and downloaded
    add(3, 'take', 'download', key=(423, 2), cam=[(0, 960, 140, 2.0), (3, 960, 150, 2.0)])
    n = 5 if m else 6
    add(n, 'take', 'download', key=(520, 0), cam=[(0, 960, 160, 2.1), (n, 960, 160, 1.95)], cap=('Paste a link. Keep the video.', 0.3, n - 0.2))
    # home: a light on, the heat up
    n = 7 if m else 8
    add(n, 'take', 'home', key=(315, 1), cam=[(0, 960, 200, 1.9), (n, 960, 200, 1.85)], cap=('Your home, a click away.', 0.3, n - 0.2))
    # a reminder, typed the way you'd say it
    n = 7 if m else 8
    add(n, 'take', 'notes', key=(270, 0.6), cam=[(0, 960, 170, 2.0), (n, 960, 180, 1.9)], cap=('Reminders, typed like you say them.', 0.5, n - 0.2))
    if m:
        # and the rest: System, the Shelf (each clicked just before its cut, so the tab is already sliding in), then the command palette, its own window, a
        # conversion typed into it (the answer shows two and a half beats in)
        bm = b
        for n, take, key in ((2, 'tabs', (212, -0.15)), (2, 'shelf', (208, -0.15)), (3, 'palette', (330, 2.4))):
            add(n, 'take', take, key=key, cam=[(0, 960, 200, 1.78), (n, 960, 200, 1.84)])
            S[-1][3]['cap'] = ('And a lot more.', bm + 0.5, bm + 6.8)   # one caption across the three cuts
    add(6 if m else 8, 'bento')
    add(131 - b, 'end')
    return S


# ---- the title, the grid, the end --------------------------------------------------------------------------------

def title(out_desk, F, t):
    """Words on the beat over the desktop, blurred and dark, which comes up as the build rises."""
    lines = [('The top of your screen', 2, 9.6), ('can do a lot more.', 10, 17.6)]
    out = out_desk
    for text, b0, b1 in lines:
        caption(out, F, text, bt(b0), bt(b1), t, y=0.53, size=176, stagger=BEAT / 2)
    # the wordmark, out of a blur
    u = out_expo((t - bt(18)) / 0.6)
    if u > 0:
        wm = brand(F, 'wordmark', 0.42)
        leave = min(1, max(0, (t - bt(23.6)) / 0.2))
        a = u * (1 - leave)
        im = wm
        bl = (1 - u) * 14 * F.k / 2 + leave * 10 * F.k / 2
        if bl > 0.3: im = cv2.GaussianBlur(wm, (0, 0), bl)
        sc = 0.97 + 0.03 * u
        im = cv2.resize(im, None, fx=sc, fy=sc, interpolation=cv2.INTER_AREA)
        al = im[..., 3:4] * a
        over(out, im[..., :3] * 255 * al, al, (F.ow - im.shape[1]) // 2, int(F.oh * 0.5 - im.shape[0] / 2))
    return out


_brand = {}
def brand(F, which, width_frac):
    key = (which, width_frac, F.ow)
    if key in _brand: return _brand[key]
    path = {'wordmark': os.path.join(ROOT, 'assets', 'wordmark-dark.png'), 'logo': os.path.join(ROOT, 'assets', 'logo-dark.png'),
            'badge': F.badge}[which]
    # PIL reads RGBA; everything here is drawn as OpenCV's BGRA
    im = np.asarray(Image.open(path).convert('RGBA'))[..., [2, 1, 0, 3]].astype(np.float32) / 255
    w = int(F.ow * width_frac)
    im = cv2.resize(im, (w, int(im.shape[0] * w / im.shape[1])), interpolation=cv2.INTER_AREA)
    _brand[key] = im
    return im


def rounded_mask(w, h, r):
    m = np.zeros((h * 2, w * 2), np.uint8)
    cv2.rectangle(m, (r * 2, 0), (w * 2 - r * 2, h * 2), 255, -1)
    cv2.rectangle(m, (0, r * 2), (w * 2, h * 2 - r * 2), 255, -1)
    for cx, cy in ((r, r), (w - r, r), (r, h - r), (w - r, h - r)):
        cv2.circle(m, (cx * 2, cy * 2), r * 2, 255, -1, lineType=cv2.LINE_AA)
    return cv2.resize(m, (w, h), interpolation=cv2.INTER_AREA).astype(np.float32)[..., None] / 255


def oklch(l, c, h):
    """OKLCH to sRGB 0..255 (clipped), as B, G, R."""
    a, b = c * math.cos(math.radians(h)), c * math.sin(math.radians(h))
    l_, m_, s_ = l + 0.3963377774 * a + 0.2158037573 * b, l - 0.1055613458 * a - 0.0638541728 * b, l - 0.0894841775 * a - 1.2914855480 * b
    L, M, S = l_ ** 3, m_ ** 3, s_ ** 3
    rgb = (4.0767416621 * L - 3.3077115913 * M + 0.2309699292 * S, -1.2684380046 * L + 2.6097574011 * M - 0.3413193965 * S,
           -0.0041960863 * L - 0.7034186147 * M + 1.7076147010 * S)
    enc = lambda x: 255 * (12.92 * x if x <= 0.0031308 else 1.055 * x ** (1 / 2.4) - 0.055)
    r, g, bl = (enc(min(max(x, 0.0), 1.0)) for x in rgb)
    return (bl, g, r)


PAGE = (12, 11, 13)       # the grid's page, near black (B, G, R)
TILE = (31, 29, 31)       # a tile: a step lighter, as raised surfaces are in the dark


class Bento:
    """The closing grid, after Apple's: dark tiles of different sizes on a near-black page, the name in the middle in
    the icon's gradient, and around it one real piece of the island per tile (or the island over the desktop or a
    game) with a short label under it. Tiles arrive from 97% and out of a blur, the name first, then outward."""
    def __init__(self, F, tiles):
        self.F, self.tiles, self.cache = F, tiles, {}

    def tile(self, i):
        if i in self.cache: return self.cache[i]
        F = self.F
        (x, y, w, h), make, label, kind = self.tiles[i]
        k = F.k
        X, Y, W, H = int(round(x * k)), int(round(y * k)), int(round(w * k)), int(round(h * k))
        band = int(58 * k) if label else 0
        if kind == 'photo':
            pic = make(W, H).astype(np.float32)
            grad = np.clip((np.linspace(0, 1, H, dtype=np.float32) - 0.6) / 0.4, 0, 1)[:, None, None] ** 1.4
            pic = pic * (1 - 0.75 * grad)
        else:
            pic = np.zeros((H, W, 3), np.float32) + np.float32(TILE)
            body = make(W, H - band)
            pic[:H - band] = body
        if label:
            a, pad, lw, _ = word_img(label, int(25 * k), 'Semibold Text', (238, 238, 242))
            al = a[..., 3:4]
            over(pic, a[..., :3] * 255 * al, al, int((W - lw) / 2) - pad, H - int(22 * k) - int(25 * k * 1.05) - pad)
        r = int(26 * k)
        m = rounded_mask(W, H, r)
        inner = rounded_mask(W - 4, H - 4, max(1, r - 2))
        edge = m.copy(); edge[2:-2, 2:-2] -= inner
        pic = pic * (1 - 0.10 * edge) + 255 * 0.10 * edge
        self.cache[i] = (X, Y, W, H, pic, m)
        return self.cache[i]

    def draw(self, out, t, t0):
        for i in range(len(self.tiles)):
            u = out_expo((t - t0 - i * BEAT / 3) / 0.55)
            if u <= 0: continue
            x, y, w, h, pic, m = self.tile(i)
            sc = 0.97 + 0.03 * u
            im, mm = pic, m
            if sc < 0.999:
                im = cv2.resize(pic, None, fx=sc, fy=sc, interpolation=cv2.INTER_AREA)
                mm = cv2.resize(m, None, fx=sc, fy=sc, interpolation=cv2.INTER_AREA)
                if mm.ndim == 2: mm = mm[..., None]
            bl = (1 - u) * 10 * self.F.k / 2
            if bl > 0.3: im = cv2.GaussianBlur(im, (0, 0), bl)
            al = mm * u
            over(out, im * al, al, x + (w - im.shape[1]) // 2, y + (h - im.shape[0]) // 2)


def wordmark(text, size, hues=(182, 258, 302)):
    """The name in the icon's own gradient (OKLCH, teal to violet), with a faint glow of the same colors behind."""
    def make(W, H):
        a, pad, lw, _ = word_img(text, int(size), 'Semibold Display')
        al = a[..., 3]
        hh, ww = al.shape
        u = np.linspace(0, 1, ww)
        cols = np.array([oklch(0.80, 0.14, hues[0] + (hues[-1] - hues[0]) * t) for t in u], np.float32)
        img = np.zeros((hh, ww, 3), np.float32) + cols[None]
        pic = np.zeros((H, W, 3), np.float32) + np.float32(TILE)
        x0, y0 = (W - ww) // 2, (H - hh) // 2 - int(size * 0.08)
        glow = np.zeros((H, W, 3), np.float32)
        over(glow, img * al[..., None], al[..., None], x0, y0)
        glow = cv2.GaussianBlur(glow, (0, 0), size * 0.35)
        pic += glow * 0.35
        over(pic, img * al[..., None], al[..., None], x0, y0)
        return pic
    return make


def chips(names, k):
    """Pills of names, centered in rows (alpha white, as the island's own chips)."""
    def make(W, H):
        pic = np.zeros((H, W, 3), np.float32) + np.float32(TILE)
        size, ph, gap = int(19 * k), int(40 * k), int(10 * k)
        rows = [names[:3], names[3:]]
        total = len(rows) * ph + (len(rows) - 1) * gap
        y = (H - total) // 2 + int(6 * k)
        for row in rows:
            imgs = [word_img(n, size, 'Semibold Text', (235, 235, 240)) for n in row]
            widths = [int(im[2] + 30 * k) for im in imgs]
            x = (W - sum(widths) - gap * (len(row) - 1)) // 2
            for (a, pad, lw, _), cw in zip(imgs, widths):
                m = rounded_mask(cw, ph, ph // 2)
                pic[y:y + ph, x:x + cw] = pic[y:y + ph, x:x + cw] * (1 - 0.10 * m) + 255 * 0.10 * m
                al = a[..., 3:4]
                over(pic, a[..., :3] * 255 * al, al, x + (cw - int(lw)) // 2 - pad, y + (ph - int(size * 1.3)) // 2 - pad + int(size * 0.05))
                x += cw + gap
            y += ph + gap
        return pic
    return make


# The GPU's encoder at its best quality setting by default: it leaves the CPU to the compositing and holds almost
# nothing in memory, where x264's slow preset at 4K60 was one of the heaviest steps. Partner Center re-encodes anyway.
ENCODERS = {
    'nvenc': ['-c:v', 'h264_nvenc', '-preset', 'p7', '-tune', 'hq', '-rc', 'vbr', '-cq', '16', '-b:v', '0', '-maxrate', '150M',
              '-bufsize', '300M', '-profile:v', 'high'],
    'x264': ['-c:v', 'libx264', '-preset', 'slow', '-crf', '14', '-x264-params', 'rc-lookahead=20'],
}


# ---- rendering -------------------------------------------------------------------------------------------------

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('work'); ap.add_argument('out')
    ap.add_argument('--scale', type=float, default=1.0)
    ap.add_argument('--from', dest='t0', type=float, default=0)
    ap.add_argument('--to', dest='t1', type=float, default=LENGTH)
    ap.add_argument('--png', default=None, help='times (s) to write as PNGs instead of a video')
    ap.add_argument('--song', default=None)
    ap.add_argument('--encoder', default='nvenc', choices=list(ENCODERS), help='nvenc: the GPU encodes (fast, little memory); x264: the CPU')
    ap.add_argument('--variant', default='B', help='B (the cut in the Store): the "And a lot more." montage before the grid; A: without it, a few shots a beat longer')
    a = ap.parse_args()
    F = Frame(int(3840 * a.scale), int(2160 * a.scale))
    F.badge = os.path.join(a.work, 'brand', 'badge.png')
    wall = Video(os.path.join(a.work, 'wallpaper.mp4'), wallpaper_vf())
    game = Video(os.path.join(a.work, 'cs2', 'cs2-clip.mp4'))
    takes = {}
    def take(name):
        # one take decoding at a time: each holds two decoders of an 8K-wide picture
        for k, v in takes.items():
            if k != name: v.close()
        if name not in takes: takes[name] = Take(a.work, name)
        return takes[name]
    S = shots(a.variant)

    # the grid's tiles: stills of the takes, through the same camera
    flat = np.zeros((2160, 3840, 3), np.uint8) + np.uint8(TILE)
    cap_dir = os.path.join(a.work, 'capture')
    cap_rows = [ln.split() for ln in open(os.path.join(cap_dir, 'reel', 'frames.txt'))]
    cap_desk = cv2.imread(os.path.join(cap_dir, 'desk.png'))
    cap_win = np.asarray(Image.open(os.path.join(cap_dir, 'window.png')).convert('RGBA'))[..., [2, 1, 0, 3]].astype(np.float32)
    cap_win[..., 3] /= 255

    def part(name, frame, box, fit=0.8, keep=False, pad=12):
        """One piece of the island (box: screen DIPs) on a tile, as big as fits. A piece cut from the island's body is
        a card of its own (the body's color, rounded, a hairline at its edge), as if lifted out of the island; whole
        pills (keep) stand on the tile as they are."""
        tk = take(name)
        got = tk.get(frame)
        tk.close()
        pad = 0 if keep else pad
        bx0, by0, bx1, by1 = box[0] - pad, box[1] - pad, box[2] + pad, box[3] + pad
        def make(W, H):
            TF = Frame(W, H); TF.take_scale = tk.s
            TF.k = min(W * fit / (bx1 - bx0), H * fit / (by1 - by0))
            cx, cy = (bx0 + bx1) / 2, (by0 + by1) / 2
            img = compose(TF, flat, got, (cx, cy, 1.0), pointer=False, clamp=False)
            ox, oy = cx - W / TF.k / 2, cy - H / TF.k / 2
            px0, py0, px1, py1 = (int(round((v - o) * TF.k)) for v, o in ((bx0, ox), (by0, oy), (bx1, ox), (by1, oy)))
            px0, py0, px1, py1 = max(0, px0), max(0, py0), min(W, px1), min(H, py1)
            out = np.zeros((H, W, 3), np.float32) + np.float32(TILE)
            if keep:
                m = np.zeros((H, W, 1), np.float32); m[py0:py1, px0:px1] = 1
                return img * m + out * (1 - m)
            cw, ch = px1 - px0, py1 - py0
            r = int(18 * TF.k)
            m = rounded_mask(cw, ch, r)
            inner = rounded_mask(cw - 2, ch - 2, max(1, r - 1))
            edge = m.copy(); edge[1:-1, 1:-1] -= inner
            card = img[py0:py1, px0:px1]
            card = card * (1 - 0.09 * edge) + 255 * 0.09 * edge
            out[py0:py1, px0:px1] = card * m + out[py0:py1, px0:px1] * (1 - m)
            return out
        return make

    def still(name, frame, fill=(0.84, 0.66), desk_t=3.0, game_desk=False):
        tk = take(name)
        got = tk.get(frame)
        isl, gl, row = got
        sx, sy, sw, sh = (float(row[k]) for k in ('shape_x', 'shape_y', 'shape_w', 'shape_h'))
        d = (game.at(1.5) if game_desk else wall.at(desk_t)).copy()
        tk.close()
        def make(tw, th):
            TF = Frame(tw, th)
            TF.take_scale = tk.s
            TF.k = max(tw / SCREEN_W, th / SCREEN_H, min(tw * fill[0] / sw, th * fill[1] / max(sh, 1)))
            return np.clip(compose(TF, d, got, (sx + sw / 2, 0, 1.0), pointer=False), 0, 255).astype(np.uint8)
        return make

    bento = None

    times = [float(x) for x in a.png.split(',')] if a.png else None
    frames = [int(round(t * FPS)) for t in times] if times else range(int(a.t0 * FPS), int(a.t1 * FPS))
    enc = None
    if not times:
        enc = subprocess.Popen(['ffmpeg', '-v', 'error', '-y', '-f', 'rawvideo', '-pix_fmt', 'bgr24', '-s', f'{F.ow}x{F.oh}', '-r', str(FPS), '-i', '-',
                                *ENCODERS[a.encoder], '-pix_fmt', 'yuv420p', '-movflags', '+faststart', a.out + '.video.mp4'], stdin=subprocess.PIPE)
    for fi in frames:
        t = fi / FPS
        beat = t / BEAT
        shot = next((s for s in S if s[0] <= beat < s[1]), S[-1])
        b0, b1, kind, arg = shot
        if kind == 'title':
            d = wall.at(t + 2)
            # the desktop comes up out of the dark and the blur as the build rises (to the next shot's start)
            u = ease(beat / 24)
            out = compose(F, d, None, (960, 540, 1.0), desk_blur=18 * (1 - u) + 2, desk_dim=0.12 + 0.5 * u)
            out = title(out, F, t)
        elif kind in ('take', 'game'):
            tk = take(arg['take']); F.take_scale = tk.s
            kf, kb = arg['key']
            frame = kf + int(round((t - bt(kb)) * FPS))
            d = game.at(max(0, t - bt(b0))) if kind == 'game' else wall.at(t + 2)
            cam = cam_at(arg['cam'], beat)
            if 'cap' in arg:
                # the island ends above the caption: the zoom is held down for this shot's tallest moment
                if 'zcap' not in arg:
                    fa, fb = kf + int((bt(b0) - bt(kb)) * FPS), kf + int((bt(b1) - bt(kb)) * FPS)
                    rows = tk.rows[max(0, fa):max(fa + 1, min(fb, tk.n))]
                    bottom = max(float(r['shape_y']) + float(r['shape_h']) for r in rows)
                    arg['zcap'] = 0.765 * SCREEN_H / max(1, bottom)
                cam = (cam[0], cam[1], max(1.0, min(cam[2], arg['zcap'])))
            out = compose(F, d, tk.get(frame), cam, pointer=arg.get('pointer', True))
            if b0 == 24:
                # the end of the build: the desktop clears from the title's blur
                u = ease((beat - 24) / 2)
                if u < 1:
                    title_like = compose(F, d, None, cam_at(arg['cam'], beat), desk_blur=2, desk_dim=0.62)
                    out = out * u + title_like * (1 - u)
            if 'cap' in arg:
                text, c0, c1 = arg['cap']
                st = arg.get('capstyle', {})
                fade = min(1, (beat - c0) * 2) * min(1, max(0, (c1 - beat) * 3 + 0.3))
                scrim(out, F, max(0, fade), 0.865)
                caption(out, F, text, bt(c0), bt(c1), t, **st)
        elif kind == 'capture':
            kf, kb = arg['key']
            frame = max(0, min(len(cap_rows) - 1, kf + int(round((t - bt(kb)) * FPS))))
            _, cx_, cy_, cid, _, phase = cap_rows[frame]
            if phase == 'overlay':
                d = cv2.imread(os.path.join(cap_dir, 'reel', f'f{frame:04d}.png'))
            else:
                # before and after the overlay: the window over the moving desktop; the shutter's flash over the frozen one
                if phase == 'flash':
                    d = (cap_desk.astype(np.float32) * (1 - 150 / 255) + 150).astype(np.uint8)
                else:
                    w = wall.at(t + 2).astype(np.float32)
                    d = np.clip(cap_win[..., :3] * cap_win[..., 3:] + w * (1 - cap_win[..., 3:]) + 0.5, 0, 255).astype(np.uint8)
            cam = cam_at(arg['cam'], beat)
            out = compose(F, d, None, cam, pointer_at=(int(cx_) / 2, int(cy_) / 2, int(cid)))
            text, c0, c1 = arg['cap']
            fade = min(1, (beat - c0) * 2) * min(1, max(0, (c1 - beat) * 3 + 0.3))
            scrim(out, F, max(0, fade), 0.865)
            caption(out, F, text, bt(c0), bt(c1), t)
        elif kind in ('bento', 'end') and bento is None:
            tiles = [   # (x, y, w, h) in DIPs of a 1920 x 1080 page; the name first, then outward
                ((526, 284, 868, 316), wordmark('Isola', 180 * F.k), None, 'word'),
                ((526, 56, 868, 214), still('strip', 300, fill=(0.8, 0.3), game_desk=True), 'Your frame rate, over any game', 'photo'),
                ((526, 614, 868, 198), part('notes', 418, (670, 82, 1250, 150), pad=8), 'Reminders, typed like you say them', 'part'),
                ((526, 826, 868, 198), part('download', 700, (670, 158, 1248, 192), pad=8), 'Paste a link, keep the video', 'part'),
                ((92, 56, 420, 414), still('music', 600, fill=(0.88, 0.78)), 'Lyrics, line by line', 'photo'),
                ((1408, 56, 420, 214), part('agent', 200, (733, -2, 1182, 90), keep=True), 'Answer AI agents in place', 'part'),
                ((92, 484, 420, 216), part('home', 560, (670, 96, 1248, 306)), 'Home Assistant', 'part'),
                ((1408, 284, 420, 179), part('tabs', 600, (670, 86, 1060, 152)), 'Weather', 'part'),
                ((92, 714, 420, 310), part('call', 530, (792, -2, 1128, 76), fit=0.88, keep=True), 'Mute any call', 'part'),
                ((1408, 477, 420, 179), chips(['Sea glass', 'Aurora', 'Halo', 'Tinted', 'Graphite', 'Ink'], F.k), 'Six themes', 'part'),
                ((1408, 670, 420, 354), part('tabs', 330, (670, 84, 960, 188)), 'Your PC at a glance', 'part'),
            ]
            bento = Bento(F, tiles)
        if kind == 'bento':
            out = np.zeros((F.oh, F.ow, 3), np.float32) + np.float32(PAGE)
            bento.draw(out, t, bt(b0))
        elif kind == 'end':   # the grid blurs and darkens; the logo and the badge
            g = np.zeros((F.oh, F.ow, 3), np.float32) + np.float32(PAGE)
            bento.draw(g, t, bt(111) - 10)
            u = ease((beat - b0) / 2.5)
            out = cv2.GaussianBlur(g, (0, 0), 1 + 40 * u * F.k / 2) * (1 - 0.72 * u)
            lu = out_expo((t - bt(b0 + 1)) / 0.6)
            if lu > 0:
                lg = brand(F, 'logo', 0.36)
                sc = 0.97 + 0.03 * lu
                im = cv2.resize(lg, None, fx=sc, fy=sc, interpolation=cv2.INTER_AREA)
                bl = (1 - lu) * 12 * F.k / 2
                if bl > 0.3: im = cv2.GaussianBlur(im, (0, 0), bl)
                al = im[..., 3:4] * lu
                over(out, im[..., :3] * 255 * al, al, (F.ow - im.shape[1]) // 2, int(F.oh * 0.39 - im.shape[0] / 2))
            caption(out, F, 'Free and open source', bt(b0 + 2), 999, t, y=0.6, size=84, weight='Regular Display', stagger=0.06, color=(225, 225, 232))
            bu = out_expo((t - bt(b0 + 3)) / 0.5)
            if bu > 0:
                bd = brand(F, 'badge', 0.2)
                im = bd
                bl = (1 - bu) * 10 * F.k / 2
                if bl > 0.3: im = cv2.GaussianBlur(bd, (0, 0), bl)
                al = im[..., 3:4] * bu
                over(out, im[..., :3] * 255 * al, al, (F.ow - im.shape[1]) // 2, int(F.oh * 0.66))
            # to black over the last half second
            out *= min(1, max(0, (LENGTH - t) / 0.5))
        frame = np.clip(out + 0.5, 0, 255).astype(np.uint8)
        if enc: enc.stdin.write(frame.tobytes())
        else:
            os.makedirs(a.out, exist_ok=True)
            cv2.imwrite(os.path.join(a.out, f'{t:06.2f}.png'), frame)
        if fi % 60 == 0: print(f'{t:5.1f}s', flush=True)
    if enc:
        enc.stdin.close(); enc.wait()
        song = a.song or os.path.join(a.work, 'music', 'mp3', '334.mp3')
        a0 = SONG_START + a.t0
        dur = (a.t1 - a.t0)
        subprocess.run(['ffmpeg', '-v', 'error', '-y', '-i', a.out + '.video.mp4', '-ss', f'{a0:.3f}', '-t', f'{dur:.3f}', '-i', song,
                        '-filter:a', f'afade=t=in:d=0.25,afade=t=out:st={max(0, dur - 1.6):.3f}:d=1.6', '-map', '0:v', '-map', '1:a',
                        '-c:v', 'copy', '-c:a', 'aac', '-b:a', '320k', '-shortest', a.out], check=True)
        os.remove(a.out + '.video.mp4')


if __name__ == '__main__':
    main()
