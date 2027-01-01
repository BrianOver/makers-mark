"""Fit one generated sound effect to a committed one-shot sample.

usage: python -I fit-sfx.py <in.wav> <out.wav> <length_seconds> [attack_ms]

Output is what SfxLibrary.LoadSample reads: 16-bit mono PCM at 22050 Hz. Level is NOT set
here; the game levels every cue to its mix-budget category when it loads the file.

  1. decode to mono 22050 Hz
  2. cut the lead-in: start 2 ms before the first sample within 30 dB of the peak
  3. trim to the requested length
  4. attack ramp (attack_ms, default 0) - the forge cues carry one on purpose, see
     AudioTests.HammerAndQuenchCues_RiseSlowerThanAnInstantAttackCue
  5. fade the last 35% to silence so the cut never clicks
  6. one-pole 60 Hz high-pass to drop rumble
"""
import subprocess
import sys
import wave

import numpy as np

SR = 22050
src, dst, length = sys.argv[1], sys.argv[2], float(sys.argv[3])
attack_ms = float(sys.argv[4]) if len(sys.argv) > 4 else 0.0

raw = subprocess.run(
    ["ffmpeg", "-v", "error", "-i", src, "-f", "f32le", "-ac", "1", "-ar", str(SR), "-"],
    check=True, capture_output=True).stdout
x = np.frombuffer(raw, dtype=np.float32).astype(np.float64)

peak = float(np.max(np.abs(x)))
onset = int(np.argmax(np.abs(x) >= peak * 10 ** (-30 / 20)))
x = x[max(0, onset - int(0.002 * SR)):][:int(length * SR)]

if attack_ms > 0:
    n = min(len(x), int(attack_ms / 1000 * SR))
    # Squared, not linear: a hit that opens on one sharp click still peaks inside a linear
    # ramp, so the softened attack would measure no different from an untreated cue.
    x[:n] *= np.linspace(0.0, 1.0, n) ** 2

n = int(len(x) * 0.35)
x[-n:] *= np.linspace(1.0, 0.0, n)

rc = 1.0 / (2 * np.pi * 60.0)
alpha = rc / (rc + 1.0 / SR)
y = np.zeros_like(x)
for i in range(1, len(x)):
    y[i] = alpha * (y[i - 1] + x[i] - x[i - 1])

y = y / max(1e-9, float(np.max(np.abs(y)))) * 0.7
with wave.open(dst, "wb") as w:
    w.setnchannels(1)
    w.setsampwidth(2)
    w.setframerate(SR)
    w.writeframes((y * 32767).astype("<i2").tobytes())
print(f"{dst.replace(chr(92), '/').split('/')[-1]}: {len(y) / SR:.2f}s attack={attack_ms:g}ms")
