"""The README's clipboard and emoji animation, dark and light.

Draws a made-up desktop with an email being written, has the tests' runner open the real panel over it, driven by its own
keys (tests/PanelReel.cs: drawn off screen, nothing shown, no input sent, the clipboard never read), then adds the
pointer the panel opened at and writes WebPs.

    python tools\\readme-media\\panel.py            # both, into assets/readme/panel-{dark,light}.webp
    python tools\\readme-media\\panel.py dark
"""
import json, math, os, subprocess, sys
from PIL import Image, ImageChops, ImageDraw

import capture
from capture import K, ROOT, cursor, font, oklch

WORK = capture.WORK.parent / 'panel'
W, H, OUT_W = 1120, 760, 900
capture.W, capture.H = W, H
POINTER = (582, 78)
EXE = ROOT / 'tests' / 'bin' / 'Release' / 'net10.0-windows10.0.26100.0' / 'win-x64' / 'Isola.Tests.exe'


def desktop(theme):
    dark = theme == 'dark'
    img = capture.gradient((0.30, 0.09, 285), (0.34, 0.08, 205)) if dark else capture.gradient((0.92, 0.05, 260), (0.93, 0.05, 170))
    d = ImageDraw.Draw(img, 'RGBA')
    win = (56, 48, 1000, 706)
    surface = oklch(0.23, 0.01, 270) if dark else (255, 255, 255)
    ink = (236, 238, 242) if dark else (31, 35, 40)
    soft = (*ink, 150)
    edge = (255, 255, 255, 28) if dark else (0, 0, 0, 30)
    for i in range(14, 0, -2):
        d.rounded_rectangle((win[0] - i, win[1] - i + 8, win[2] + i, win[3] + i + 8), 14 + i, fill=(0, 0, 0, 6 if dark else 4))
    d.rounded_rectangle(win, 12, fill=surface, outline=edge)
    d.text((win[0] + 20, win[1] + 12), 'New message', font=font('segoeui.ttf', 16), fill=soft)
    cx, cy = win[2] - 26, win[1] + 21
    d.line((cx - 5, cy - 5, cx + 5, cy + 5), fill=soft); d.line((cx - 5, cy + 5, cx + 5, cy - 5), fill=soft)
    d.rectangle((cx - 51, cy - 5, cx - 41, cy + 5), outline=soft); d.line((cx - 97, cy, cx - 87, cy), fill=soft)
    x0, y = win[0] + 34, win[1] + 42
    d.line((win[0], y, win[2], y), fill=edge)
    for name, value in (('To', 'sam@example.com'), ('Subject', 'Photos from Saturday')):
        d.text((x0, y + 15), name, font=font('segoeui.ttf', 18), fill=soft)
        d.text((x0 + 84, y + 15), value, font=font('segoeui.ttf', 18), fill=ink)
        y += 54
        d.line((x0, y, win[2] - 34, y), fill=edge)
    return img, (x0 / K, (y + 26) / K)


def photo():
    """The copied picture: hills under an evening sky."""
    w, h, s = 640, 400, 2
    img = Image.new('RGB', (w * s, h * s))
    d = ImageDraw.Draw(img)
    for y in range(h * s):
        t = y / (h * s)
        d.line((0, y, w * s, y), fill=oklch(0.55 + 0.30 * t, 0.12, 300 + 110 * t))
    d.ellipse((400 * s, 120 * s, 490 * s, 210 * s), fill=oklch(0.95, 0.08, 90))
    for base, amp, wave, off, col in ((250, 34, 210, 0.4, (0.52, 0.10, 330)), (300, 28, 150, 2.1, (0.40, 0.09, 300)), (350, 18, 120, 4.0, (0.28, 0.07, 285))):
        top = [(x, (base + amp * math.sin(x / s / wave * 2 * math.pi / 2 + off)) * s) for x in range(0, w * s + 1, 8)]
        d.polygon([(0, h * s), *top, (w * s, h * s)], fill=oklch(*col))
    out = WORK / 'photo.png'
    img.resize((w, h), Image.LANCZOS).save(out)
    return out


def build(theme):
    WORK.mkdir(parents=True, exist_ok=True)
    frames_dir = WORK / theme
    back, body = desktop(theme)
    raw = WORK / f'{theme}.bgra'
    raw.write_bytes(back.convert('RGBA').tobytes('raw', 'BGRA'))
    layout = {'W': W, 'H': H, 'Dpi': round(K * 96), 'Dark': theme == 'dark', 'Backdrop': str(raw), 'Body': body, 'Pointer': POINTER,
              'Picture': str(photo()), 'Typed': 'Hi Sam,\nThe album is up:\n'}
    (WORK / f'{theme}.json').write_text(json.dumps(layout))
    env = dict(os.environ, ISOLA_HOME=str(WORK / 'home'))   # its emoji pictures are kept here, never in your own data
    r = subprocess.run([str(EXE), '--panel-reel', str(frames_dir), str(WORK / f'{theme}.json')], capture_output=True, text=True, env=env)
    print((r.stdout.strip().splitlines() or [''])[-1])
    if r.returncode != 0: sys.exit((r.stdout + r.stderr)[-2000:])
    cur, (hx, hy) = cursor(32512)
    kept, durs, n = [], [], 0
    for f in sorted(frames_dir.glob('f*.png')):
        img = Image.open(f).convert('RGBA')
        img.alpha_composite(cur, (POINTER[0] - hx, POINTER[1] - hy))
        img = img.convert('RGB').resize((OUT_W, round(H * OUT_W / W)), Image.LANCZOS)
        n += 1
        if kept and ImageChops.difference(img, kept[-1]).getbbox() is None:   # a run of identical frames becomes one longer frame
            durs[-1] += 1000 / 30; continue
        kept.append(img); durs.append(1000 / 30)
    dst = ROOT / 'assets' / 'readme' / f'panel-{theme}.webp'
    kept[0].save(dst, save_all=True, append_images=kept[1:], duration=[round(d) for d in durs], loop=0, quality=82, method=6)
    print(f'{n} frames -> {len(kept)} kept, {dst.stat().st_size // 1024} KB -> {dst.name}')


if __name__ == '__main__':
    for t in sys.argv[1:] or ['dark', 'light']: build(t)
