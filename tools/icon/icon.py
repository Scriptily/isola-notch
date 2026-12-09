"""This app's icon in the suite's design language (suite.py): its mark and its colors.

    python tools/icon/icon.py

writes assets/island.png and assets/island.ico, then redraws the Store tiles (store/make_tiles.py) and the
README logos (tools/readme-media/logos.py) from them, and a preview sheet in .work/icon/.

A new app: pick a mark no sibling uses and a hue range that doesn't overlap theirs (README.md has the list),
set GLYPH and LOOK, run this, and look at the sheet at 16 px before anything else.
"""
import subprocess, sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
sys.path.insert(0, str(HERE))
from suite import Look, cut_i, sheet, write

GLYPH = cut_i
LOOK = Look(hues=(182, 258, 302))     # teal to violet, the island's own glow

if __name__ == "__main__":
    assets = ROOT / "assets"
    write(GLYPH, LOOK, assets / "island.png", assets / "island.ico")
    print("icon written to", assets)
    for script in (ROOT / "store" / "make_tiles.py", ROOT / "tools" / "readme-media" / "logos.py"):
        if script.exists():
            subprocess.run([sys.executable, str(script)], check=True, cwd=script.parent)
    work = ROOT / ".work" / "icon"
    work.mkdir(parents=True, exist_ok=True)
    sheet([(ROOT.name, GLYPH, LOOK)], work / "sheet.png")
    print("preview in", work / "sheet.png")
