"""Master one generated music bed into a seamless loop at the game's MusicBed level.

usage: python -I master_bed.py <in.mp3> <out.ogg> [target_rms_dbfs]

Steps (the recipe in godot/assets/audio/MUSIC-PROVENANCE.md):
  1. decode to 48 kHz stereo float
  2. equal-power head-to-tail fold; the (length, fold) pair is chosen by measuring the
     head-vs-tail level lurch across the wrap, never assumed
  3. gain to the target RMS, true-peak limiter with make-up gain disabled
  4. encode libvorbis -q:a 5
"""
import math
import subprocess
import sys

import numpy as np

SR = 48000
src, dst = sys.argv[1], sys.argv[2]
target_rms = float(sys.argv[3]) if len(sys.argv) > 3 else -12.5

raw = subprocess.run(
    ["ffmpeg", "-v", "error", "-i", src, "-f", "f32le", "-ac", "2", "-ar", str(SR), "-"],
    check=True, capture_output=True).stdout
x = np.frombuffer(raw, dtype=np.float32).reshape(-1, 2).astype(np.float64)
total = len(x) / SR


def db(v):
    return 20 * math.log10(max(float(np.sqrt(np.mean(v ** 2))), 1e-9))


def fold(length_s, fold_s):
    n, f = int(length_s * SR), int(fold_s * SR)
    out = x[:n].copy()
    t = (np.arange(f) / f)[:, None]
    out[:f] = x[:f] * np.sqrt(t) + x[n:n + f] * np.sqrt(1 - t)
    return out


best = None
for fold_s in (4, 6, 8, 10):
    for length_s in (48, 50, 52, 54, 55):
        if length_s + fold_s > total:
            continue
        y = fold(length_s, fold_s)
        lurch = abs(db(y[:SR]) - db(y[-SR:]))
        if best is None or lurch < best[0]:
            best = (lurch, length_s, fold_s, y)

lurch, length_s, fold_s, y = best
gain_db = target_rms - db(y)
tmp = dst + ".f32"
(y * (10 ** (gain_db / 20))).astype(np.float32).tofile(tmp)
subprocess.run(
    ["ffmpeg", "-v", "error", "-y", "-f", "f32le", "-ac", "2", "-ar", str(SR), "-i", tmp,
     "-af", "alimiter=limit=0.80:level=disabled:attack=5:release=80",
     "-c:a", "libvorbis", "-q:a", "5", dst],
    check=True)
import os
os.remove(tmp)
print(f"{os.path.basename(dst)}: length={length_s}s fold={fold_s}s seam_lurch={lurch:.2f}dB gain={gain_db:+.1f}dB")
