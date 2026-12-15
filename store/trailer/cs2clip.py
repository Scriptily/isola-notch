"""
The gameplay under the trailer's performance strip: a few seconds of a 4K60 recording, its HUD as recorded except two
small spots softly blurred (a cannabis-leaf avatar and a kill-feed name in drug slang, which don't belong in a Store
trailer), and the date stamp along its bottom edge cropped.

  python cs2clip.py <recording> <start s> <seconds> <out.mp4>
"""
import subprocess, sys
import numpy as np, cv2

W, H = 3840, 2160
# (x, y, w, h) in the 4K frame
BOXES = [(1472, 0, 124, 122), (3350, 148, 272, 62)]
FEATHER = 10   # small boxes: a wide feather would leave their middles half sharp


def mask():
    m = np.zeros((H, W), np.float32)
    for x, y, w, h in BOXES:
        m[y:y + h, x:x + w] = 1
    m = cv2.GaussianBlur(m, (0, 0), FEATHER)
    return m[..., None]


def main():
    src, start, secs, out = sys.argv[1], float(sys.argv[2]), float(sys.argv[3]), sys.argv[4]
    m = mask()
    dec = subprocess.Popen(['ffmpeg', '-v', 'error', '-ss', str(start), '-t', str(secs), '-i', src, '-an', '-f', 'rawvideo', '-pix_fmt', 'bgr24', '-'], stdout=subprocess.PIPE)
    enc = subprocess.Popen(['ffmpeg', '-v', 'error', '-y', '-f', 'rawvideo', '-pix_fmt', 'bgr24', '-s', f'{W}x{H}', '-r', '60', '-i', '-',
                            '-vf', 'crop=3784:2128:28:0,scale=3840:2160:flags=lanczos', '-c:v', 'libx264', '-preset', 'slow', '-crf', '10', '-pix_fmt', 'yuv420p', out], stdin=subprocess.PIPE)
    n = 0
    while True:
        b = dec.stdout.read(W * H * 3)
        if len(b) < W * H * 3: break
        f = np.frombuffer(b, np.uint8).reshape(H, W, 3).astype(np.float32)
        blurred = cv2.GaussianBlur(f, (0, 0), 28)
        enc.stdin.write(np.clip(blurred * m + f * (1 - m) + 0.5, 0, 255).astype(np.uint8).tobytes())
        n += 1
    enc.stdin.close(); enc.wait()
    print(n, 'frames')


if __name__ == '__main__':
    main()
