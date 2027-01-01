"""The README's two animations of arranging windows, dark and light: two windows joining, and the ready-made layouts.

Draws a made-up desktop and the windows on it (switcher.py's: every name and number invented), and has the tests' runner
drag them with a made-up hand through Isola's own arranging (tests/ArrangeReel.cs: drawn off screen, nothing shown, no
input sent, this computer's windows never looked at). A window lays itself out anew at every size it has on its way, so
the runner goes through it twice: first for the sizes, then with a picture of each.

    python tools\\readme-media\\arrange.py                  # both, dark and light, into assets/readme/{arrange,layouts}-*.webp
    python tools\\readme-media\\arrange.py join dark
"""
import json, os, shutil, subprocess, sys
from PIL import Image, ImageChops

import capture
import switcher as sw
from capture import K, ROOT, oklch

WORK = capture.WORK.parent / 'arrange'
W, H, WORKAREA, OUT_W, FPS = sw.W, sw.H, sw.WORKAREA, 1280, 30   # as wide as they're drawn: brought down they came out soft on a sharp screen
capture.W, capture.H = W, H
STORIES = {
    'join': ('arrange', [('Browser', (660, 96, 1216, 656)), ('Chat', (120, 236, 480, 596))]),
    'layouts': ('layouts', [('Browser', (150, 170, 890, 660)), ('Player', (560, 250, 1180, 640)), ('Chat', (90, 330, 450, 690))]),
}
DRAW = {app: (title, draw, glyph, hue) for app, title, draw, glyph, hue, *_ in sw.WINDOWS}
POINTER = {'join': (560, 690), 'layouts': (620, 720)}


def raw(img, path):
    img = img.convert('RGBA'); r, g, b, a = img.split()
    path.write_bytes(Image.merge('RGBA', [ImageChops.multiply(x, a) for x in (r, g, b)] + [a]).tobytes('raw', 'BGRA'))
    return [str(path), img.width, img.height]


_film = []
def film():
    """switcher.py's drive at night without its window: slow to draw and the same for every take, so it's kept."""
    kept = WORK / 'film'
    if not _film:
        if len(list(kept.glob('*.png'))) < sw.FRAMES:
            kept.mkdir(parents=True, exist_ok=True)
            for i, p in enumerate(sw.video(1000, 606, sw.Look(True))): p.crop((0, sw.BAR + 1, p.width, p.height)).save(kept / f'{i:02d}.png')
        _film.extend(Image.open(kept / f'{i:02d}.png').convert('RGB') for i in range(sw.FRAMES))
    return _film


def picture(app, w, h, n, look):
    if app != 'Player': return DRAW[app][1](w, h, look)
    now = film()[n]   # a film keeps its shape in whatever window it's in
    img, _ = sw.frame(DRAW[app][0], w, h, look)
    inside = Image.new('RGB', (w, h - sw.BAR - 1), (0, 0, 0)); k = min(w / now.width, inside.height / now.height)
    f = now.resize((round(now.width * k), round(now.height * k)), Image.LANCZOS); inside.paste(f, ((w - f.width) // 2, (inside.height - f.height) // 2))
    img.paste(inside, (0, sw.BAR + 1))
    return img


def run(frames, layout):
    r = subprocess.run([str(sw.EXE), '--arrange-reel', str(frames), str(layout)], capture_output=True, text=True, env=dict(os.environ, ISOLA_HOME=str(WORK / 'home')))   # never your own data
    if r.returncode != 0: sys.exit((r.stdout + r.stderr)[-3000:])
    return r.stdout.strip()


def build(story, theme):
    look = sw.Look(theme == 'dark'); here = WORK / f'{story}-{theme}'; pics = here / 'pics'
    shutil.rmtree(here, ignore_errors=True); pics.mkdir(parents=True)
    back = capture.gradient((0.42, 0.11, 285), (0.46, 0.10, 205)) if look.dark else capture.gradient((0.80, 0.09, 265), (0.84, 0.09, 175))
    arrow, hot = capture.cursor(32512, 128); sizer, hot2 = capture.cursor(32644, 128)
    name, windows = STORIES[story]
    layout = {'Story': story, 'W': W, 'H': H, 'Dpi': round(K * 96), 'Work': WORKAREA, 'PointerSize': 44, 'Fps': FPS, 'Dry': True, 'Pics': str(pics), 'Pointer': POINTER[story],
              'Backdrop': raw(back, here / 'back.bgra'), 'Arrow': raw(arrow, here / 'arrow.bgra'), 'Sizer': raw(sizer, here / 'sizer.bgra'),
              'ArrowHot': [hot[0] / arrow.width, hot[1] / arrow.height], 'SizerHot': [hot2[0] / sizer.width, hot2[1] / sizer.height],
              'Windows': [{'App': a, 'Title': DRAW[a][0], 'Rect': r, 'Video': a == 'Player', 'Icon': raw(sw.icon(*DRAW[a][2:]), here / f'{a}-icon.bgra')} for a, r in windows]}
    file = here / 'layout.json'; file.write_text(json.dumps(layout)); run(here / 'frames', file)
    need = (pics / 'need.txt').read_text().split('\n')
    for line in filter(None, need):
        app, w, h, n = line.split(); raw(picture(app, int(w), int(h), int(n), look), pics / f'{app}-{w}-{h}-{n}.bgra')
    file.write_text(json.dumps(dict(layout, Dry=False))); print(run(here / 'frames', file))
    kept, durs = [], []
    for f in sorted((here / 'frames').glob('f*.png')):
        img = Image.open(f).convert('RGB').resize((OUT_W, round(H * OUT_W / W)), Image.LANCZOS)
        if kept and ImageChops.difference(img, kept[-1]).getbbox() is None: durs[-1] += 1000 / FPS; continue   # a run of identical frames becomes one longer frame
        kept.append(img); durs.append(1000 / FPS)
    dst = ROOT / 'assets' / 'readme' / f'{name}-{theme}.webp'
    kept[0].save(dst, save_all=True, append_images=kept[1:], duration=[round(d) for d in durs], loop=0, quality=80, method=4)
    print(f'{len(kept)} frames kept, {dst.stat().st_size // 1024} KB -> {dst.name}')
    shutil.rmtree(pics)


if __name__ == '__main__':
    stories = [a for a in sys.argv[1:] if a in STORIES] or list(STORIES); themes = [a for a in sys.argv[1:] if a in ('dark', 'light')] or ['dark', 'light']
    for s in stories:
        for t in themes: build(s, t)
