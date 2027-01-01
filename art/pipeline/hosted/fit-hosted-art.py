"""Fit two generated candidates to the game's committed sprite sizes.

usage: python -I fit_art.py <bryn.png> <wall.png> <out_dir>
"""
import sys
from PIL import Image

bryn_src, wall_src, out = sys.argv[1], sys.argv[2], sys.argv[3]

# --- mentor-bryn: square crop around head and shoulders, 56x56 -------------------------------
b = Image.open(bryn_src).convert("RGBA")
w, h = b.size
# Head sits in the upper-middle; crop a square that keeps hair top and the apron straps.
side = int(w * 0.66)
left = (w - side) // 2
top = int(h * 0.02)
b = b.crop((left, top, left + side, top + side)).resize((56, 56), Image.LANCZOS)
b.save(f"{out}/mentor-bryn.png")

# --- memorial-wall: key out the green, trim, fold to 2.5:1, 80x32 ----------------------------
im = Image.open(wall_src).convert("RGBA")
px = im.load()
W, H = im.size
for y in range(H):
    for x in range(W):
        r, g, bl, a = px[x, y]
        if g > 140 and g > r * 1.5 and g > bl * 1.5:
            px[x, y] = (0, 0, 0, 0)
im = im.crop(im.getbbox())
W, H = im.size
target_w = int(H * 2.5)
half = target_w // 2
folded = Image.new("RGBA", (half * 2, H), (0, 0, 0, 0))
folded.paste(im.crop((0, 0, half, H)), (0, 0))
folded.paste(im.crop((W - half, 0, W, H)), (half, 0))
small = folded.resize((80, 32), Image.LANCZOS)
# Hard alpha: a venue sprite with soft green-fringed edges reads as a halo on grass.
sp = small.load()
for y in range(32):
    for x in range(80):
        r, g, bl, a = sp[x, y]
        if a < 128:
            sp[x, y] = (0, 0, 0, 0)
        else:
            if g > r * 1.25 and g > bl * 1.25:  # residual green spill
                g = (r + bl) // 2
            sp[x, y] = (r, g, bl, 255)
small.save(f"{out}/memorial-wall.png")
print("ok", b.size, small.size, "wall trimmed", (W, H))
