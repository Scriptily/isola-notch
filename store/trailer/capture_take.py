"""
The trailer's capture-mode footage: the README's made-up "Launch plan" window (tools/readme-media/capture.py draws it;
here every coordinate and font size is scaled 2.5x, so it is sharp on a 4K screen) over a frame of the wallpaper as the
trailer shows it, and the real capture overlay driven over that desktop at 60 frames a second (tests/CaptureReel.cs,
its trailer sequence). Writes <work>/capture/: window.png (the window alone, for the frames before and after the
overlay, over the moving wallpaper), desk.bgra (what the overlay freezes), layout.json, and the reel's frames.

  python capture_take.py <work dir> <wallpaper time s>
"""
import json, os, subprocess, sys, types
import numpy as np, cv2
from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
sys.path.insert(0, os.path.join(ROOT, 'tools', 'readme-media'))
sys.path.insert(0, HERE)
import capture as readme   # noqa: E402
import edit                # noqa: E402

S = 2.5          # the README desktop is 1280 x 800: its window at this size sits between the overlay's toolbar and the caption
W, H = 3840, 2160
DX = (W - int(1280 * S)) // 2   # centered
SHIFT = 235      # pixels up: the window's top just under the toolbar


class Scaled:
    """ImageDraw with every coordinate multiplied by S (and textlength divided back), so drawing code written for
    1280 x 800 draws the same picture that much larger and as sharp."""
    def __init__(self, img):
        self.d = ImageDraw.Draw(img, 'RGBA')

    @staticmethod
    def _s(v):
        return [x * S for x in v] if isinstance(v, (list, tuple)) else v * S

    def rounded_rectangle(self, box, radius=0, **kw):
        if kw.get('outline') is not None: kw.setdefault('width', 2)
        self.d.rounded_rectangle(self._s(box), radius * S, **kw)

    def rectangle(self, box, **kw):
        if kw.get('outline') is not None: kw.setdefault('width', 2)
        self.d.rectangle(self._s(box), **kw)

    def line(self, xy, fill=None, width=1):
        self.d.line(self._s(xy), fill=fill, width=max(2, int(width * S * 0.7)))

    def text(self, xy, text, **kw):
        self.d.text(self._s(xy), text, **kw)

    def textlength(self, text, font=None):
        return self.d.textlength(text, font=font) / S


def main():
    work, wt = sys.argv[1], float(sys.argv[2])
    out = os.path.join(work, 'capture')
    os.makedirs(out, exist_ok=True)
    orig_font = readme.font
    readme.font = lambda name, size: orig_font(name, size * S)
    readme.ImageDraw = types.SimpleNamespace(Draw=lambda img, mode=None: Scaled(img))
    size = (int(1280 * S), int(800 * S))
    # drawn twice: see-through, for the window's shadow on the wallpaper, and on the window's own color, for the window.
    # Its lines and quieter text are translucent, and on a see-through picture those leave holes the wallpaper shows in
    readme.gradient = lambda c0, c1: Image.new('RGBA', size, (0, 0, 0, 0))
    shadow, layout = readme.desktop('dark')
    readme.gradient = lambda c0, c1: Image.new('RGB', size, readme.oklch(0.23, 0.01, 270))
    solid, _ = readme.desktop('dark')
    x0, y0, x1, y1 = (v * S for v in layout['Window'])
    inside = Image.new('L', (size[0] * 2, size[1] * 2), 0)
    ImageDraw.Draw(inside).rounded_rectangle([2 * x0, 2 * y0, 2 * x1 + 1, 2 * y1 + 1], 2 * 12 * S, fill=255)
    solid.putalpha(inside.resize(size, Image.LANCZOS))
    shadow.alpha_composite(solid)
    window = Image.new('RGBA', (W, H), (0, 0, 0, 0))
    window.alpha_composite(shadow.crop((0, SHIFT, size[0], size[1])), (DX, 0))
    window.save(os.path.join(out, 'window.png'))

    # what the overlay freezes: the wallpaper at the moment it opens, the window over it
    wall = edit.Video(os.path.join(work, 'wallpaper.mp4'), edit.wallpaper_vf())
    desk = wall.at(wt).astype(np.float32)
    win = np.asarray(window).astype(np.float32)
    a = win[..., 3:4] / 255
    desk = win[..., [2, 1, 0]] * a + desk * (1 - a)
    bgra = np.concatenate([np.clip(desk + 0.5, 0, 255).astype(np.uint8), np.full((H, W, 1), 255, np.uint8)], axis=2)
    bgra.tofile(os.path.join(out, 'desk.bgra'))
    cv2.imwrite(os.path.join(out, 'desk.png'), bgra[..., :3])

    def sc(r):
        return [int(v * S - SHIFT if i % 2 else v * S + DX) for i, v in enumerate(r)]
    L = {'W': W, 'H': H, 'Dpi': 192, 'Backdrop': os.path.abspath(os.path.join(out, 'desk.bgra')), 'Trailer': True}
    for k in ('Window', 'Area', 'Chart', 'Para', 'Email', 'Note', 'Swatch', 'Start'):
        L[k] = sc(layout[k])
    L['Start'] = [2600, 1500]
    json.dump(L, open(os.path.join(out, 'layout.json'), 'w'))
    env = dict(os.environ, CAPTURE_FPS='60')
    r = subprocess.run(['dotnet', 'run', '-c', 'Release', '--no-build', '--', '--capture-reel', os.path.abspath(os.path.join(out, 'reel')),
                        os.path.abspath(os.path.join(out, 'layout.json'))], cwd=os.path.join(ROOT, 'tests'), env=env, capture_output=True, text=True)
    print(r.stdout.strip()[-400:] or r.stderr[-2000:])
    if r.returncode: sys.exit(1)


if __name__ == '__main__':
    main()
