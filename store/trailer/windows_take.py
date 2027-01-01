"""
The trailer's scene of what Isola does in Windows' place: windows that join and the layouts, its Alt+Tab, and its
clipboard panel, in one go on one desktop. The windows are made up (tools/readme-media/switcher.py draws them, here at
4K); what they do is Isola's own code, driven off screen by tests/ArrangeReel.cs (its story "trailer"), which puts every
drop, click and key on a beat of cut.json. Writes <work>/windows/windows.mkv, which edit.py plays from the scene's first
beat.

  python windows_take.py <work dir> [--fps 60]
  python windows_take.py <work dir> --still 2.8     one moment of it without the island, as windows/still.png (stills.py)
"""
import argparse, json, math, os, shutil, subprocess, sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from PIL import Image

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent.parent
sys.path.insert(0, str(ROOT / 'tools' / 'readme-media')); sys.path.insert(0, str(HERE))
import arrange, panel, switcher as sw   # noqa: E402
import edit                             # noqa: E402

W, H, DIPS = 3840, 2160, 1440           # the screen is 1440 x 810 DIPs: everything on it reads in a small player too
K = W / DIPS
S = 3                                   # the windows are drawn at 3 pixels to theirs, and brought to their size


def letter(w, h, look):
    look = sw.Look(True); look.surface, look.raised = sw.oklch(0.31, 0.014, 270), sw.oklch(0.37, 0.014, 270)   # in front of the others, so lighter
    img, d = sw.frame('New message', w, h, look)
    y = sw.BAR
    d.text((34, y + 27), 'To', font=sw.font('segoeui.ttf', 16), fill=look.soft, anchor='lm')
    d.text((74, y + 27), 'sam@example.com', font=sw.font('segoeui.ttf', 16), fill=look.ink, anchor='lm')
    d.line((34, y + 52, w - 34, y + 52), fill=look.edge)
    return img


LINE = sw.BAR + 62                      # where the email's first line is
WINDOWS = [   # last used first: where each is (DIPs), and whether it waits out of sight
    ('Chat', (170, 190, 560, 640), False), ('Browser', (700, 96, 1300, 690), False), ('Player', (380, 130, 1060, 590), True),
    ('Letter', (330, 46, 1010, 520), True), ('Photos', (300, 120, 1010, 590), True),
]
DRAW = dict(arrange.DRAW, Letter=('New message', letter, '\ue715', 235))


def picture(app, w, h, n, look):
    """A window at its exact size in 4K pixels: laid out in DIPs, drawn larger than it's shown and brought down."""
    dw, dh = math.ceil(w / K), math.ceil(h / K)
    if app == 'Player':
        img, _ = sw.frame('Night drive', dw, dh, look)
        inside = Image.new('RGB', (dw * S, (dh - sw.BAR - 1) * S)); f = FILM[n]; k = min(inside.width / f.width, inside.height / f.height)
        f = f.resize((round(f.width * k), round(f.height * k)), Image.LANCZOS); inside.paste(f, ((inside.width - f.width) // 2, (inside.height - f.height) // 2))
        img.paste(inside, (0, (sw.BAR + 1) * S))
    else: img = DRAW[app][1](dw, dh, look)
    return img.resize((w, h), Image.LANCZOS, box=(0, 0, min(img.width, w / K * S), min(img.height, h / K * S)))


FILM = []
def film(here):
    """switcher.py's drive at night, large enough for 4K; slow to draw, so it's kept."""
    kept = here / 'film'
    if len(list(kept.glob('*.png'))) < sw.FRAMES:
        kept.mkdir(parents=True, exist_ok=True); was, sw.S = sw.S, 3
        for i, p in enumerate(sw.video(680, 421, sw.Look(True))): p.crop((0, (sw.BAR + 1) * 3, p.width, p.height)).save(kept / f'{i:02d}.png')
        sw.S = was
    FILM.extend(Image.open(kept / f'{i:02d}.png').convert('RGB') for i in range(sw.FRAMES))


def main():
    ap = argparse.ArgumentParser(); ap.add_argument('work'); ap.add_argument('--fps', type=int, default=60); ap.add_argument('--keep', action='store_true', help='use the windows drawn last time')
    ap.add_argument('--still', type=float)
    a = ap.parse_args(); work = Path(a.work).resolve(); here = work / 'windows'; pics = here / 'pics'
    if not a.keep: shutil.rmtree(pics, ignore_errors=True)
    pics.mkdir(parents=True, exist_ok=True); (here / 'home').mkdir(exist_ok=True); panel.WORK.mkdir(parents=True, exist_ok=True)
    film(here); sw.S = S; look = sw.Look(True); px = lambda r: [round(v * K) for v in r]
    b0, b1 = edit.SCENES['windows']
    clock = edit.WallClock([ln.split()[5] for ln in open(work / 'capture' / 'reel' / 'frames.txt')]); start = clock.at(round(edit.bt(b0) * edit.FPS))
    raw = arrange.raw; pointer = lambda cid: edit.cursor(cid, 128)

    def cursor(cid, name):
        """Windows' pointer at 128 pixels, as edit.py draws it (premultiplied already)."""
        import numpy as np
        col, al, hot, size = pointer(cid); im = np.dstack([col, al * 255]).clip(0, 255).astype('uint8')
        (here / f'{name}.bgra').write_bytes(im.tobytes()); return [str(here / f'{name}.bgra'), size, size], [hot[0] / size, hot[1] / size]
    arrow, hot = cursor('Arrow', 'arrow'); sizer, hot2 = cursor('SizeWE', 'sizer')
    layout = {'Story': 'trailer', 'W': W, 'H': H, 'Dpi': round(K * 96), 'Work': H, 'Fps': a.fps, 'Dry': True, 'Pics': str(pics), 'Pointer': px((470, 560)), 'Beat': edit.BEAT, 'Beats': b1 - b0,
              'Backdrop': raw(Image.new('RGB', (W, H)), here / 'back.bgra'), 'Arrow': arrow, 'Sizer': sizer, 'ArrowHot': hot, 'SizerHot': hot2, 'Picture': str(panel.photo()),
              'Typed': 'Dinner is booked: ', 'Line': LINE, 'CapsAt': 772, 'Lit': True,
              'Film': f'-v error -ss {start:.4f} -i "{work / "wallpaper.mp4"}" -vf "{edit.wallpaper_vf()},fps={a.fps}" -f rawvideo -pix_fmt bgra -',
              'Out': str(here / 'windows.mkv'), 'Codec': '-c:v hevc_nvenc -preset p4 -rc constqp -qp 10 -pix_fmt yuv444p',
              'Windows': [{'App': n, 'Title': DRAW[n][0], 'Rect': px(r), 'Video': n == 'Player', 'Away': w, 'Icon': raw(sw.icon(*DRAW[n][2:4]), here / f'{n}-icon.bgra')} for n, r, w in WINDOWS]}
    if a.still is not None:   # a look at the layouts alone: the island isn't on every screen, and it isn't what the picture is about
        layout.update(Island=False, Still=a.still, Film=layout['Film'].replace(f'-ss {start:.4f}', f'-ss {start + a.still:.4f}')); del layout['Out'], layout['Codec']
    file = here / 'layout.json'

    def run(**kw):
        file.write_text(json.dumps(dict(layout, **kw)))
        r = subprocess.run([str(sw.EXE), '--arrange-reel', str(here / 'frames'), str(file)], capture_output=True, text=True, env=dict(os.environ, ISOLA_HOME=str(here / 'home')))   # never your own data
        if r.returncode: sys.exit((r.stdout + r.stderr)[-3000:])
        return r.stdout.strip()
    run(Dry=True); need = [ln.split() for ln in (pics / 'need.txt').read_text().split('\n') if ln]
    need = [(app, int(w), int(h), int(n)) for app, w, h, n in need if not (pics / f'{app}-{w}-{h}-{n}.bgra').exists()]
    print(len(need), 'window pictures', flush=True)
    with ThreadPoolExecutor(4) as pool: list(pool.map(lambda q: raw(picture(*q, look), pics / '{}-{}-{}-{}.bgra'.format(*q)), need))
    print(run(Dry=False))
    if a.still is not None: next((here / 'frames').glob('f*.png')).replace(here / 'still.png')


if __name__ == '__main__':
    main()
