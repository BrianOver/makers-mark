"""Fit a hosted-model render of the market building to the venue art contract.

usage: python -I fit-market.py <render.png> <out.png> [height]

  1. key out the flat green ground
  2. shift the red roof toward the town's purple, so it sits with the tavern and forge
  3. downsample to (height - 2) px tall, harden alpha, remove green spill
  4. keep only the largest 4-connected opaque component (VenueArtContractTests assertion 3)
  5. pad 1px of transparent margin on every side (assertion 1)
"""
import colorsys
import sys
from collections import deque

import numpy as np
from PIL import Image

src, dst = sys.argv[1], sys.argv[2]
height = int(sys.argv[3]) if len(sys.argv) > 3 else 124

a = np.array(Image.open(src).convert("RGBA")).astype(np.int32)
r, g, b = a[..., 0], a[..., 1], a[..., 2]
a[..., 3] = np.where((g > 140) & (g > r * 1.5) & (g > b * 1.5), 0, 255)
im = Image.fromarray(a.astype(np.uint8), "RGBA")
im = im.crop(im.getbbox())
inner = height - 2
im = im.resize((round(im.width * inner / im.height), inner), Image.LANCZOS)
px = np.array(im).astype(np.int32)
px[..., 3] = np.where(px[..., 3] < 128, 0, 255)

H, W = px.shape[:2]
for y in range(H):
    for x in range(W):
        rr, gg, bb, aa = px[y, x]
        if aa == 0:
            continue
        if gg > rr * 1.25 and gg > bb * 1.25:  # residual green spill
            gg = (rr + bb) // 2
        h, s, v = colorsys.rgb_to_hsv(rr / 255, gg / 255, bb / 255)
        deg = h * 360
        if s > 0.28 and (deg >= 325 or deg <= 12):  # the red roof and awning, not the brown timber
            h = ((deg - 48) % 360) / 360
            rr, gg, bb = (int(c * 255) for c in colorsys.hsv_to_rgb(h, min(1.0, s * 1.05), v * 0.92))
        px[y, x] = (rr, gg, bb, 255)

opaque = px[..., 3] > 0
label = np.zeros((H, W), dtype=np.int32)
best, best_size, n = 0, 0, 0
for y in range(H):
    for x in range(W):
        if opaque[y, x] and label[y, x] == 0:
            n += 1
            size, q = 0, deque([(y, x)])
            label[y, x] = n
            while q:
                cy, cx = q.popleft()
                size += 1
                for ny, nx in ((cy + 1, cx), (cy - 1, cx), (cy, cx + 1), (cy, cx - 1)):
                    if 0 <= ny < H and 0 <= nx < W and opaque[ny, nx] and label[ny, nx] == 0:
                        label[ny, nx] = n
                        q.append((ny, nx))
            if size > best_size:
                best, best_size = n, size
px[label != best] = (0, 0, 0, 0)

out = Image.fromarray(px.astype(np.uint8), "RGBA")
out = out.crop(out.getbbox())
canvas = Image.new("RGBA", (out.width + 2, out.height + 2), (0, 0, 0, 0))
canvas.paste(out, (1, 1))
canvas.save(dst)
print("size", canvas.size, "components kept 1 of", n)
