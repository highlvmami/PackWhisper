"""Renders assets/branding/logo.ico (Windows icon) from the same drawing as logo.svg.

Usage: python scripts/make_icon.py   (requires Pillow)
Keep the coordinates in sync with assets/branding/logo.svg.
"""
from pathlib import Path
from PIL import Image, ImageDraw

S = 16  # supersampling: draw at 64*16 px, then downscale for smooth edges
root = Path(__file__).resolve().parents[1] / "assets" / "branding"


def p(x, y):
    return (x * S, y * S)


img = Image.new("RGBA", (64 * S, 64 * S), (0, 0, 0, 0))
d = ImageDraw.Draw(img)
d.rounded_rectangle([0, 0, 64 * S - 1, 64 * S - 1], radius=14 * S, fill="#0f172a")
for x in (16, 48):
    d.line([p(x, 12), p(x, 52)], fill="#38bdf8", width=4 * S)
d.line([p(18, 20), p(44, 30)], fill="#a3e635", width=int(3.5 * S))
d.polygon([p(44, 30), p(37, 29.5), p(40.5, 24)], fill="#a3e635")
d.line([p(46, 36), p(20, 46)], fill="#f472b6", width=int(3.5 * S))
d.polygon([p(20, 46), p(24, 40.2), p(27.2, 45.5)], fill="#f472b6")

big = img.resize((256, 256), Image.LANCZOS)
big.save(root / "logo-256.png")
big.save(root / "logo.ico", sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
print("written", root / "logo.ico")
