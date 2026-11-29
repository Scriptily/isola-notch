"""The repository's social preview (1280x640, what a shared GitHub link shows): the Store's hero art cropped to
2:1, the laptop with its lyrics on the right, the logo with the tagline and a line of what Isola is on the left.
GitHub takes it only through its web page: Settings -> General -> Social preview.

  python social.py <super-hero-art.png> <out.png>
"""
import sys
from pathlib import Path
from PIL import Image, ImageDraw
import logos

W, H = 1280, 640
art = Image.open(sys.argv[1]).convert("RGBA")              # 1920x1080
# the art a little smaller than the card's height, so the whole laptop fits (its lid reaches the art's top edge),
# against the art's own dark, flush right
k = 0.62
small = art.resize((round(art.width * k), round(art.height * k)), Image.LANCZOS)
bg = small.getpixel((2, 2))                                  # the art's own dark, so its edge doesn't show
card = Image.new("RGBA", (W, H), bg)
# its left edge fades in over 120 px instead of starting at a line
fade = Image.new("L", small.size, 255)
fd = ImageDraw.Draw(fade)
for x in range(120):
    fd.line((x, 0, x, small.height), fill=int(255 * x / 120))
small.putalpha(Image.composite(small.getchannel("A"), Image.new("L", small.size, 0), fade))
card.alpha_composite(small, (W - small.width, 14))

# a soft shade behind the words, so they read over the stars (in OKLCH-like steps: plain alpha on black)
shade = Image.new("L", (W, H), 0)
d = ImageDraw.Draw(shade)
for x in range(W):
    a = max(0.0, 1 - x / 760) ** 1.6
    d.line((x, 0, x, H), fill=int(170 * a))
card = Image.composite(Image.new("RGBA", (W, H), bg), card, shade)

logo = logos.with_icon(True, True)                           # icon, "Isola", the tagline (dark backgrounds)
scale = 520 / logo.width
logo = logo.resize((round(logo.width * scale), round(logo.height * scale)), Image.LANCZOS)
x0, y0 = 72, (H - logo.height) // 2 - 34
card.alpha_composite(logo, (x0, y0))

f = logos.font(24, 450, 14)
line = "Free · Open source · No account · No telemetry"
ImageDraw.Draw(card).text((x0 + 4, y0 + logo.height + 34), line, font=f, fill=(200, 200, 212, 255))

card.convert("RGB").save(sys.argv[2], optimize=True)
print(sys.argv[2], card.size)
