#!/usr/bin/env python3
"""Pixel comparison of an app capture with a reference render, inside the spike's scope
(rail and side panel: x < 304; thread header: y < 58).

usage: compare_pixels.py <reference.png (2880x1800)> <app.png (1440x900 or 2880x1800)> <out-prefix>
Writes <out-prefix>.diff.png (reference | app | amplified difference) and prints numbers.
The reference is box-filtered down to the capture's scale when the capture is 1x.
"""
import sys
import numpy as np
from PIL import Image

ref = Image.open(sys.argv[1]).convert("RGB")
app = Image.open(sys.argv[2]).convert("RGB")
prefix = sys.argv[3]
scale = app.size[0] // 1440
if ref.size != app.size:
    ref = ref.resize(app.size, Image.BOX)

r = np.asarray(ref).astype(np.int16)
a = np.asarray(app).astype(np.int16)
h, w, _ = r.shape
mask = np.zeros((h, w), bool)
mask[:, : 304 * scale] = True
mask[: 58 * scale, :] = True

d = np.abs(r - a).max(axis=2)
dm = d[mask]
print(f"capture scale {scale}x, pixels in scope {dm.size}")
print(f"mean abs difference (0-255, max channel): {dm.mean():.2f}")
for t in (8, 32, 96):
    print(f"pixels differing by more than {t}: {(dm > t).mean() * 100:.2f}%")

# flat-colour check: the modal colour of a few solid areas
def modal(img, box):
    crop = np.asarray(img.crop(tuple(v * scale for v in box))).reshape(-1, 3)
    vals, counts = np.unique(crop, axis=0, return_counts=True)
    return "#%02x%02x%02x" % tuple(vals[counts.argmax()])

areas = {
    "rail background": (2, 300, 54, 700),
    "panel background": (70, 520, 290, 840),
    "surface (header)": (1000, 4, 1100, 10),
    "new-thread button": (12, 52, 20, 60),
    "active row": (66, 206, 90, 230),
    "panel right border": (303, 300, 304, 600),
    "header bottom border": (600, 57, 1000, 58),
    "pause button fill": (1152, 15, 1160, 20),
}
print("flat colours, reference vs app:")
for name, box in areas.items():
    print(f"  {name:22s} {modal(ref, box)}  {modal(app, box)}")

amp = np.clip(d * 3, 0, 255).astype(np.uint8)
amp[~mask] = 0
cw, ch = 304 * scale, min(h, 520 * scale)
panel = Image.new("RGB", (cw * 3 + 2 * 8, ch), (255, 0, 255))
panel.paste(ref.crop((0, 0, cw, ch)), (0, 0))
panel.paste(app.crop((0, 0, cw, ch)), (cw + 8, 0))
panel.paste(Image.fromarray(amp).convert("RGB").crop((0, 0, cw, ch)), (2 * cw + 16, 0))
panel.save(prefix + ".panel-diff.png")

hw0, hh = 304 * scale, 58 * scale
header = Image.new("RGB", (w - hw0, hh * 3 + 2 * 4), (255, 0, 255))
header.paste(ref.crop((hw0, 0, w, hh)), (0, 0))
header.paste(app.crop((hw0, 0, w, hh)), (0, hh + 4))
header.paste(Image.fromarray(amp).convert("RGB").crop((hw0, 0, w, hh)), (0, 2 * hh + 8))
header.save(prefix + ".header-diff.png")
Image.fromarray(amp).save(prefix + ".diff.png")
