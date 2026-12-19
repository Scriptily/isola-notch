"""The repository's social preview (1280x640, what a shared GitHub link shows): the Store's hero art cropped to
2:1, the open island whole at its top, and under it the logo with the tagline and a line of what Isola is.
GitHub takes it only through its web page: Settings -> General -> Social preview.

  python social.py <hero-art.png> <out.png>
"""
import sys
from PIL import Image, ImageDraw
import logos

W, H = 1280, 640
art = Image.open(sys.argv[1]).convert("RGBA")              # 3840x2160, the island hanging from its top edge
art = art.resize((W, round(art.height * W / art.width)), Image.LANCZOS)
card = art.crop((0, 0, W, H))

# the desktop darkens toward the bottom, under the words
shade = Image.new("L", (W, H), 0)
d = ImageDraw.Draw(shade)
for y in range(H):
    d.line((0, y, W, y), fill=int(225 * min(1, max(0, (y / H - 0.62) / 0.26)) ** 1.1))
card = Image.composite(Image.new("RGBA", (W, H), (6, 4, 12, 255)), card, shade)

logo = logos.with_icon(True, True)                           # icon, "Isola", the tagline (dark backgrounds)
k = 400 / logo.width
logo = logo.resize((round(logo.width * k), round(logo.height * k)), Image.LANCZOS)
x0, cy = 56, 572                                             # GitHub asks for 40 px clear all round
card.alpha_composite(logo, (x0, cy - logo.height // 2))

f = logos.font(22, 450, 14)
line = "Free · Open source · No account · No telemetry"
dr = ImageDraw.Draw(card)
w = dr.textlength(line, font=f)
dr.text((W - 56 - w, cy), line, font=f, fill=(214, 214, 224, 255), anchor="lm")

card.convert("RGB").save(sys.argv[2], optimize=True)
print(sys.argv[2], card.size)
