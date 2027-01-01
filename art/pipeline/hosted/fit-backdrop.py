"""Fit a hosted-model venue render to the watch strip: 1024x260.

usage: python -I fit-backdrop.py <render.png> <out.png> [top_fraction]

The strip is 3.94:1 and the renders come back about 2.33:1, so a band is cut from the render at
full width. top_fraction (default 0.38) is where the band starts, as a fraction of the height left
over: the walkable floor sits in the lower third of the render and has to stay in the band.
"""
import sys
from PIL import Image

src, dst = sys.argv[1], sys.argv[2]
top_fraction = float(sys.argv[3]) if len(sys.argv) > 3 else 0.38
im = Image.open(src).convert("RGB")
band = round(im.width * 260 / 1024)
top = round((im.height - band) * top_fraction)
im.crop((0, top, im.width, top + band)).resize((1024, 260), Image.LANCZOS).save(dst)
print(dst.replace(chr(92), "/").split("/")[-1], im.size, "band", band, "top", top)
