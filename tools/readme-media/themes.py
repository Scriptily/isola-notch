"""The README's themes picture: the six themes side by side, from the pictures the
theme picker in Settings shows (assets/themes, drawn by the island's own renderer;
make them again with the tests' --theme-previews command), with each one's name.
A dark version (GitHub's dark page) and a white one, like the other README images.

  python tools\\readme-media\\themes.py
"""
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[2]
THEMES = [("aurora", "Aurora"), ("glass", "Sea glass"), ("halo", "Halo"),
          ("tinted", "Tinted"), ("graphite", "Graphite"), ("ink", "Ink")]
COLS, W, GAP, LABEL, RADIUS = 3, 420, 18, 34, 14


def main():
    font = ImageFont.truetype("C:/Windows/Fonts/seguisb.ttf", 17)
    shots = [Image.open(ROOT / "assets" / "themes" / f"notch-{k}.jpg").convert("RGB") for k, _ in THEMES]
    h = round(W * shots[0].height / shots[0].width)
    rows = (len(THEMES) + COLS - 1) // COLS
    size = (COLS * W + (COLS - 1) * GAP, rows * (h + LABEL) + (rows - 1) * GAP)
    for theme, bg, ink in (("dark", "#0d1117", "#e6edf3"), ("light", "#ffffff", "#1f2328")):
        sheet = Image.new("RGB", size, bg)
        draw = ImageDraw.Draw(sheet)
        for i, ((_, name), shot) in enumerate(zip(THEMES, shots)):
            x, y = (i % COLS) * (W + GAP), (i // COLS) * (h + LABEL + GAP)
            card = shot.resize((W, h), Image.LANCZOS)
            mask = Image.new("L", (W * 4, h * 4), 0)
            ImageDraw.Draw(mask).rounded_rectangle((0, 0, W * 4 - 1, h * 4 - 1), RADIUS * 4, fill=255)
            sheet.paste(card, (x, y), mask.resize((W, h), Image.LANCZOS))
            draw.text((x + W / 2, y + h + LABEL / 2 + 1), name, font=font, fill=ink, anchor="mm")
        out = ROOT / "assets" / "readme" / f"themes-{theme}.webp"
        sheet.save(out, "WEBP", quality=90, method=6)
        print(out, sheet.size)


if __name__ == "__main__":
    main()
