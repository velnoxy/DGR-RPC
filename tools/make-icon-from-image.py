"""Turn a flat-background illustration into app.ico + a 512px PNG for Discord's small asset.
Background is removed by flood-filling near-white from the image border, so white areas inside the outline stay.
Usage: python tools/make-icon-from-image.py <input.png>
"""
import sys
from collections import deque
from pathlib import Path
from PIL import Image, ImageFilter

src = Path(sys.argv[1])
root = Path(__file__).resolve().parent.parent
im = Image.open(src).convert("RGBA")
w, h = im.size
px = im.load()

def is_bg(p, tol=28):
    return p[0] >= 255 - tol and p[1] >= 255 - tol and p[2] >= 255 - tol

# flood fill from every border pixel
seen = bytearray(w * h)
q = deque()
for x in range(w):
    q.append((x, 0)); q.append((x, h - 1))
for y in range(h):
    q.append((0, y)); q.append((w - 1, y))
while q:
    x, y = q.popleft()
    if x < 0 or y < 0 or x >= w or y >= h or seen[y * w + x]:
        continue
    if not is_bg(px[x, y]):
        continue
    seen[y * w + x] = 1
    q.extend(((x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1)))

alpha = Image.new("L", (w, h), 255)
ap = alpha.load()
for y in range(h):
    for x in range(w):
        if seen[y * w + x]:
            ap[x, y] = 0
# soften the cut edge a little and shave the white fringe
alpha = alpha.filter(ImageFilter.MinFilter(3)).filter(ImageFilter.GaussianBlur(0.8))
im.putalpha(alpha)

# crop to content, pad to a square with a small margin
bbox = im.getchannel("A").point(lambda v: 255 if v > 8 else 0).getbbox()
im = im.crop(bbox)
side = int(max(im.size) * 1.08)
sq = Image.new("RGBA", (side, side), (0, 0, 0, 0))
sq.paste(im, ((side - im.width) // 2, (side - im.height) // 2), im)
big = sq.resize((512, 512), Image.LANCZOS)

(root / "assets").mkdir(exist_ok=True)
for name in ("small_icon.png",):
    target = root / "assets" / name
    if target.exists():
        target.replace(root / "assets" / ("old_" + name))
    big.save(target)

ico = root / "PukeyRpcSettings" / "app.ico"
if ico.exists():
    ico.replace(ico.with_name("app_old.ico.bak"))
big.save(ico, format="ICO", sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
print("ok", big.size, ico.stat().st_size, "bytes")
