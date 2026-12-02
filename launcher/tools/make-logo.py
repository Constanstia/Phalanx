"""Phalanx's icon and banner from the logo picture (1376 x 768: the P with crossed spears, then the word).

    python -I make-logo.py <picture> <assets folder>
"""
import os
import sys
from PIL import Image, ImageDraw, ImageFilter

src, out = sys.argv[1], sys.argv[2]
im = Image.open(src).convert("RGB")
im.load()
assert im.size == (1376, 768), f"the crops below are for the 1376 x 768 logo, not {im.size}"
ground = im.getpixel((5, 5))  # charcoal, (26, 30, 31); MainForm.Ground is the same
source = os.path.join(out, "phalanx-logo-source.webp")
if os.path.abspath(src) != os.path.abspath(source):
    im.save(source, quality=95)


def rounded(square, radius_share):
    """The picture with rounded, see-through corners."""
    n = square.size[0]
    mask = Image.new("L", (n * 2, n * 2), 0)
    ImageDraw.Draw(mask).rounded_rectangle([0, 0, n * 2 - 1, n * 2 - 1], radius=int(n * 2 * radius_share), fill=255)
    square = square.convert("RGBA")
    square.putalpha(mask.resize((n, n), Image.LANCZOS))
    return square


# The icon: the P with its crossed spears alone (the word is unreadable at 16 to 48 px).
# The "h" (x from 438, between the spear heads above and the spear ends below) and anything
# right of the spear tips (x from 505) become ground.
emblem = im.copy()
d = ImageDraw.Draw(emblem)
d.rectangle([438, 262, 1375, 514], fill=ground)
d.rectangle([505, 0, 1375, 767], fill=ground)
emblem = emblem.crop((105, 160, 555, 610))  # 450 x 450 around the emblem
icon = rounded(emblem, 0.17)
icon.save(os.path.join(out, "phalanx-flame-g.png"))
big = icon.resize((256, 256), Image.LANCZOS)
big.save(os.path.join(out, "phalanx-flame.ico"), sizes=[(256, 256), (128, 128), (64, 64), (48, 48), (32, 32), (24, 24), (16, 16)])

# The banner in the window: the whole logo, its edges faded into the window's ground.
banner = im.crop((130, 140, 1240, 630))
edge = Image.new("L", banner.size, 0)
ImageDraw.Draw(edge).rectangle([22, 22, banner.size[0] - 22, banner.size[1] - 22], fill=255)
banner = Image.composite(banner, Image.new("RGB", banner.size, ground), edge.filter(ImageFilter.GaussianBlur(10)))
banner.save(os.path.join(out, "phalanx-banner.png"))
print("ok: ground", ground, "banner", banner.size, "icon", icon.size)
