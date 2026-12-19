"""
The gameplay under the trailer's performance strip: a few seconds of a 4K60 recording, with the date stamp along its
bottom edge cropped. Pick a moment with nothing in its HUD that doesn't belong in a Store trailer (names, avatars, chat).

  python cs2clip.py <recording> <start s> <seconds> <out.mp4>
"""
import subprocess, sys

src, start, secs, out = sys.argv[1:5]
subprocess.run(['ffmpeg', '-v', 'error', '-y', '-ss', start, '-t', secs, '-i', src, '-an', '-vf', 'crop=3784:2128:28:0,scale=3840:2160:flags=lanczos',
                '-r', '60', '-c:v', 'h264_nvenc', '-preset', 'p7', '-cq', '12', '-b:v', '0', '-pix_fmt', 'yuv420p', out], check=True)
