"""The README's Announce notifications animation, dark and light.

Has the tests' runner draw the real island with made-up notices, off screen, and under it what the voice says about each,
in step with the sound Isola's own voice made for it (tests/AnnounceReel.cs: nothing is shown or played), and writes WebPs.
It needs the English voice on this PC: turn on Settings -> Notifications -> Announce notifications once, or pass its folder.

    python tools\\readme-media\\announce.py            # both, into assets/readme/announce-{dark,light}.webp
    python tools\\readme-media\\announce.py dark
    set ISOLA_VOICES=C:\\somewhere\\voices              # another folder with the voice in it
"""
import json, os, subprocess, sys
from pathlib import Path
from PIL import Image, ImageChops, ImageDraw

import capture
from capture import ROOT, oklch

WORK = capture.WORK.parent / 'announce'
W, H, OUT_W = 1280, 440, 900
capture.W, capture.H = W, H
EXE = ROOT / 'tests' / 'bin' / 'Release' / 'net10.0-windows10.0.26100.0' / 'win-x64' / 'Isola.Tests.exe'
VOICES = Path(os.environ.get('ISOLA_VOICES') or Path(os.environ['LOCALAPPDATA']) / 'Isola' / 'voices')


def chat():
    """An icon for the chat app: a speech bubble, no real app's logo."""
    s = 4 * 96
    img = Image.new('RGBA', (s, s))
    d = ImageDraw.Draw(img)
    d.rounded_rectangle((0, 0, s - 1, s - 1), s * 0.24, fill=oklch(0.55, 0.19, 275))
    d.rounded_rectangle((s * 0.20, s * 0.24, s * 0.80, s * 0.66), s * 0.16, fill='white')
    d.polygon([(s * 0.32, s * 0.60), (s * 0.32, s * 0.82), (s * 0.54, s * 0.62)], fill='white')
    for x in (0.36, 0.5, 0.64):
        d.ellipse((s * (x - 0.035), s * 0.415, s * (x + 0.035), s * 0.485), fill=oklch(0.55, 0.19, 275))
    out = WORK / 'chat.png'
    img.resize((96, 96), Image.LANCZOS).save(out)
    return out


def build(theme):
    WORK.mkdir(parents=True, exist_ok=True)
    dark = theme == 'dark'
    back = capture.gradient((0.30, 0.09, 285), (0.34, 0.08, 205)) if dark else capture.gradient((0.92, 0.05, 260), (0.93, 0.05, 170))
    raw = WORK / f'{theme}.bgra'
    raw.write_bytes(back.convert('RGBA').tobytes('raw', 'BGRA'))
    frames = WORK / theme
    (WORK / f'{theme}.json').write_text(json.dumps({'W': W, 'H': H, 'Dark': dark, 'Backdrop': str(raw), 'Chat': str(chat()), 'Voice': 'serena', 'Voices': str(VOICES)}))
    r = subprocess.run([str(EXE), '--announce-reel', str(frames), str(WORK / f'{theme}.json')], capture_output=True, text=True, env=dict(os.environ, ISOLA_HOME=str(WORK / 'home')))
    print(r.stdout.strip())
    if r.returncode != 0: sys.exit((r.stdout + r.stderr)[-2000:])
    kept, durs, n = [], [], 0
    for f in sorted(frames.glob('f*.png')):
        img = Image.open(f).convert('RGB').resize((OUT_W, round(H * OUT_W / W)), Image.LANCZOS)
        n += 1
        if kept and ImageChops.difference(img, kept[-1]).getbbox() is None:
            durs[-1] += 1000 / 30; continue
        kept.append(img); durs.append(1000 / 30)
    dst = ROOT / 'assets' / 'readme' / f'announce-{theme}.webp'
    kept[0].save(dst, save_all=True, append_images=kept[1:], duration=[round(d) for d in durs], loop=0, quality=82, method=6)
    print(f'{n} frames -> {len(kept)} kept, {dst.stat().st_size // 1024} KB -> {dst.name}')


if __name__ == '__main__':
    for t in sys.argv[1:] or ['dark', 'light']: build(t)
