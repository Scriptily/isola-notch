"""
The Store listing's screenshots and its 16:9 hero art, from the trailer's takes: the island large at the top of the
same desktop, a two-line headline under it, and the sentence that says what it does.

  python stills.py <work dir> <out folder> [--takes takes] [--scale 1] [--only 1,3]

Run it after the takes, the capture footage and the game clip exist (README.md). The clipboard panel, the window switcher
and the spoken call are drawn by the tests' runner (tests/StoreShots.cs, tests/AnnounceReel.cs): build the tests in Release
first, and have the English voice Serena downloaded (ISOLA_VOICES says where, if not in Isola's data folder). The Store wants PNGs of at least
1366 x 768 and up to 3840 x 2160, ten at most; the hero art has no text of ours on it, as the Store asks.
"""
import argparse, json, os, subprocess, sys
import numpy as np, cv2
from PIL import Image, ImageChops

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import edit   # noqa: E402
from edit import SCREEN_W, SCREEN_H, over, word_img   # noqa: E402

# name, scene, beat of the scene, the wallpaper's second, the camera (x, y, zoom), headline, sentence
SHOTS = [
    ('music', 'music', 9.5, 8.0, (960, 232, 1.72), ('Your music,', 'line by line.'), ('Live lyrics, covers and a visualizer,', 'at the top of your screen.')),
    ('clipboard', '@clipboard', None, 8.0, None, ('A better Win+V,', 'where you type.'), ('Search what you copied, paste several at once,', 'or find an emoji by name.')),
    ('alt-tab', '@switcher', None, 14.0, None, ('Alt+Tab,', 'done better.'), ('Live windows on the screen you are using.', 'Type to find one, or put two side by side.')),
    ('windows', '@windows', None, None, None, ('Windows that', 'click together.'), ('Drag one near another and they join,', 'or to the top edge for ready-made layouts.')),
    ('both', '@both', None, 8.0, None, ('Win+V and Alt+Tab,', 'done better.'), ('Search what you copied and paste several at once.', 'Type to find a window, or put two side by side.')),
    ('voices', '@voices', None, 28.0, None, ('Notifications,', 'out loud.'), ('Hear who is calling and what came in,', 'in a natural voice made on your PC.')),
    ('notifications', 'reply', 5.4, 12.0, (960, 112, 2.5), ('Answer', 'where it lands.'), ('Notifications with their buttons', 'and a box to reply in.')),
    ('games', 'strip', 3.7, None, (960, 170, 1.65), ('Your frame rate,', 'over any game.'), ('Temperatures, memory and network too,', 'with your song tucked under.')),
    ('capture', 'capture', None, None, None, ('Capture it. Mark it up.',), ('Screenshots, video and GIFs,', 'text and colors from the screen.')),
    ('launcher', 'pins', 1.0, 24.0, (960, 130, 2.0), ('Open anything', 'from one box.'), ('Alt+Space for your pinned apps,', 'files, math and commands.')),
    ('themes', 'themes', None, 8.0, None, ('Six looks.', 'One island.'), ('From frosted sea glass to plain black,', 'as a notch or a floating pill.')),
    ('home', 'home', 4.8, 20.0, (960, 238, 1.72), ('Your home,', 'a click away.'), ('Home Assistant lights, climate,', 'scenes and locks, live.')),
]
MARGIN = 92   # DIPs of the 1920 x 1080 page


def navy(W, H):
    """The hero art's desk: the Store colors its page from the hero art, and the wallpaper's magenta made it bright
    pink. The app icon's colors instead: near-black navy, a blue glow behind the island, violet and teal at its sides."""
    k = W / 3840
    yy, xx = np.mgrid[0:H, 0:W].astype(np.float32)
    def glow(cx, cy, rx, ry): return (np.clip(1 - np.sqrt(((xx - cx * k) / (rx * k)) ** 2 + ((yy - cy * k) / (ry * k)) ** 2), 0, 1) ** 2)[..., None]
    def bgr(h): return np.array([int(h[4:6], 16), int(h[2:4], 16), int(h[0:2], 16)], np.float32)
    d = np.ones((H, W, 3), np.float32) * bgr('070a14')
    d += glow(1920, 520, 1700, 1000) * (bgr('1c3a74') - bgr('070a14'))
    d += glow(1100, 700, 900, 700) * bgr('3a1d6e') * 0.45
    d += glow(2750, 650, 900, 700) * bgr('0e5a6e') * 0.45
    return d


def line(out, F, text, x, y, size, weight, alpha=1.0, right=False):
    """One line of text, its baseline row starting at y; x is its left edge, or its right one."""
    size = int(size * F.k)
    im, pad, w, _ = word_img(text, size, weight)
    px = int(round(x * F.k - pad - (w if right else 0)))
    al = im[..., 3:4] * alpha
    over(out, im[..., :3] * 255 * al, al, px, int(round(y * F.k - pad)))


def words(out, F, head, sub):
    """The headline bottom left, the sentence bottom right, over a wash that keeps both readable."""
    yy = np.linspace(0, 1, F.oh, dtype=np.float32)[:, None, None]
    out *= 1 - 0.78 * np.clip((yy - 0.5) / 0.42, 0, 1) ** 1.3
    for i, t in enumerate(head): line(out, F, t, MARGIN, 914 + (i + 1 - len(head)) * 92, 84, 'Semibold Display')
    for i, t in enumerate(sub): line(out, F, t, SCREEN_W - MARGIN, 918 + i * 38, 27, 'Semibold Text', 0.78, right=True)


def rounded(out, F, tile, x, y, r=22):
    """A picture in a rounded tile with a fine light edge, its corner at x, y."""
    tw, th = tile.shape[1], tile.shape[0]
    m = edit.rounded_mask(tw, th, int(r * F.k)); inner = np.zeros_like(m)
    e = max(1, int(F.k)); inner[e:-e, e:-e] = edit.rounded_mask(tw - 2 * e, th - 2 * e, int((r - 1) * F.k))
    tile = tile * (1 - 0.14 * (m - inner)) + 255 * 0.14 * (m - inner)
    px, py = int(x * F.k), int(y * F.k)
    out[py:py + th, px:px + tw] = tile * m + out[py:py + th, px:px + tw] * (1 - m)


# of the trailer's windows scene (windows_take.py; the second one is its --still 2.8): where it's from, and the left, top and width of what's shown, in 4K pixels
GLASS, LAYOUTS = (0.92, 690, 150, 2900), ('still.png', 150, 0, 2860)


def take(work, at):
    if isinstance(at, str): return cv2.imread(os.path.join(work, 'windows', at))
    r = subprocess.run(['ffmpeg', '-v', 'error', '-ss', str(at), '-i', os.path.join(work, 'windows', 'windows.mkv'), '-frames:v', '1', '-f', 'rawvideo', '-pix_fmt', 'bgr24', '-'], capture_output=True, check=True)
    return np.frombuffer(r.stdout, np.uint8).reshape(2160, 3840, 3)


def reels(work, wall):
    """The three pictures the tests' runner draws, each over the wallpaper; the folder they're in."""
    sys.path.insert(0, os.path.join(HERE, '..', '..', 'tools', 'readme-media'))
    import panel, switcher, announce
    here = os.path.join(os.path.abspath(work), 'reels'); os.makedirs(os.path.join(here, 'home'), exist_ok=True)
    for m in (panel, announce): os.makedirs(m.WORK, exist_ok=True)

    def raw(name, img):
        img = img.convert('RGBA'); a = img.getchannel('A')
        img = Image.merge('RGBA', [ImageChops.multiply(x, a) for x in img.split()[:3]] + [a])
        path = os.path.join(here, name + '.bgra')
        with open(path, 'wb') as f: f.write(img.tobytes('raw', 'BGRA'))
        return [path, img.width, img.height]

    def desk(scene, dim):
        t = next(s[3] for s in SHOTS if s[1] == scene)
        return Image.fromarray(np.clip(wall.at(t).astype(np.float32) * dim, 0, 255).astype(np.uint8)[..., ::-1])

    def run(verb, layout):
        path = os.path.join(here, verb[2:] + '.json')
        with open(path, 'w') as f: json.dump(layout, f)
        r = subprocess.run([str(panel.EXE), verb, here, path], capture_output=True, text=True, env=dict(os.environ, ISOLA_HOME=os.path.join(here, 'home')))
        if r.returncode: sys.exit((r.stdout + r.stderr)[-2000:])

    switcher.S = 2; windows = []
    w = switcher.WINDOWS
    for app, title, draw, glyph, hue, _, r, _ in w[:4] + [w[5], w[4]] + w[6:]:   # so they fall into two even rows
        pic = draw(r[2] - r[0], r[3] - r[1], switcher.Look(True))
        windows.append({'App': app, 'Title': title, 'Rect': r, 'Icon': raw(app + '-icon', switcher.icon(glyph, hue)), 'Pic': raw(app, pic[8] if isinstance(pic, list) else pic)})
    run('--store-shots', {'Backdrop': raw('desk', desk('@clipboard', 0.8)), 'Picture': str(panel.photo()), 'Windows': windows})
    run('--announce-reel', {'W': 3840, 'H': 2160, 'Dark': True, 'Backdrop': raw('desk2', desk('@voices', 0.6))[0], 'Chat': str(announce.chat()),
                            'Voice': 'serena', 'Voices': str(announce.VOICES), 'Scale': 4.6, 'Still': 1, 'Down': 262})
    return here


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('work'); ap.add_argument('out')
    ap.add_argument('--takes', default='takes'); ap.add_argument('--scale', type=float, default=1.0); ap.add_argument('--only', default='')
    a = ap.parse_args()
    os.makedirs(a.out, exist_ok=True)
    W, H = int(3840 * a.scale), int(2160 * a.scale)
    wall = edit.Video(os.path.join(a.work, 'wallpaper.mp4'), edit.wallpaper_vf())
    only = {int(x) for x in a.only.split(',')} if a.only else None

    def page():
        F = edit.Frame(W, H); F.k = W / SCREEN_W
        return F

    def shot(F, scene, frame, desk, cam):
        tk = edit.Take(os.path.join(a.work, a.takes), scene)
        F.take_scale = tk.s
        got = tk.get(min(frame, tk.n - 1)); tk.close()
        return edit.compose(F, desk, got, cam, pointer=False)

    def save(name, out):
        Image.fromarray(np.clip(out + 0.5, 0, 255).astype(np.uint8)[..., ::-1]).save(os.path.join(a.out, name + '.png'))
        print(name, flush=True)

    drawn = reels(a.work, wall) if any(s[1][0] == '@' and s[1] != '@windows' and (not only or i in only) for i, s in enumerate(SHOTS, 1)) else None
    beat = lambda scene, b: int(round(b * edit.BEAT * edit.FPS))   # into the take (the launcher's isn't in the trailer)
    for i, (name, scene, b, wt, cam, head, sub) in enumerate(SHOTS, 1):
        if only and i not in only: continue
        F = page()
        if scene == '@windows':
            out = cv2.GaussianBlur(cv2.resize(wall.at(8.0).copy(), (W, H), interpolation=cv2.INTER_AREA), (0, 0), 30 * F.k).astype(np.float32) * 0.42
            gap, h = 24, 640; w = (SCREEN_W - 2 * MARGIN - gap) / 2
            for n, (at, x, y, wide) in enumerate((GLASS, LAYOUTS)):
                tile = cv2.resize(take(a.work, at)[y:y + int(wide * h / w), x:x + wide], (int(w * F.k), int(h * F.k)), interpolation=cv2.INTER_AREA).astype(np.float32)
                rounded(out, F, tile, MARGIN + n * (w + gap), 72)
        elif scene[0] == '@':
            out = cv2.resize(cv2.imread(os.path.join(drawn, scene[1:] + '.png')), (W, H), interpolation=cv2.INTER_AREA).astype(np.float32)
        elif scene == 'capture':
            reel = cv2.imread(os.path.join(a.work, 'capture', 'reel', 'f0262.png'))
            out = cv2.resize(reel, (W, H), interpolation=cv2.INTER_AREA).astype(np.float32)
        elif scene == 'themes':
            desk = wall.at(wt).copy()
            out = cv2.GaussianBlur(cv2.resize(desk, (W, H), interpolation=cv2.INTER_AREA), (0, 0), 30 * F.k).astype(np.float32) * 0.42
            gap, w = 24, (SCREEN_W - 2 * MARGIN - 2 * 24) / 3
            h = 326
            for k in range(6):
                x, y = MARGIN + (k % 3) * (w + gap), 72 + (k // 3) * (h + gap)
                TF = edit.Frame(int(w * F.k), int(h * F.k)); TF.k = w * F.k / 780
                tile = shot(TF, 'themes', beat('themes', k + 0.85), desk, (960, h * 780 / w / 2, 1.0))
                rounded(out, F, tile, x, y)
        else:
            if wt is None:
                game = edit.Video(os.path.join(a.work, 'cs2', 'cs2-clip.mp4')); desk = game.at(1.2).copy(); game.p.kill()
            else: desk = wall.at(wt).copy()
            out = shot(F, scene, beat(scene, b), desk, cam)
        out = np.ascontiguousarray(out, dtype=np.float32)
        words(out, F, head, sub)
        save(f'{i}-{name}', out)
    if not only or 0 in only:
        F = page()
        save('hero-art', shot(F, 'music', beat('music', 9.5), navy(W, H), (960, 270, 1.62)))


if __name__ == '__main__':
    main()
