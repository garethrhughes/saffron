#!/usr/bin/env python3
"""Ink boxes of some text runs, reference vs a 2x app capture, in CSS px. usage: compare_text_ink.py <reference.png> <app-2x.png>"""
import sys
import numpy as np
from PIL import Image

ref = np.asarray(Image.open(sys.argv[1]).convert("RGB")).astype(int)
app = np.asarray(Image.open(sys.argv[2]).convert("RGB")).astype(int)
# name: search region in CSS px (x0, y0, x1, y1), chosen to hold only that text
regions = {
    "thread title (17/600)": (320, 10, 570, 48),
    "WORKSPACE (12/600, tracked)": (66, 12, 200, 36),
    "SCRATCHPAD (10/700, tracked)": (66, 46, 200, 66),
    "Outline for the agents talk (13/400)": (92, 72, 290, 99),
    "saffron (13/600)": (92, 172, 290, 199),
    "active thread, truncated (13/500)": (92, 205, 272, 232),
    "opus (mono 11)": (240, 404, 290, 430),
    "Anthropic (12/400)": (84, 866, 160, 896),
    "~/Documents/saffron (mono 12)": (572, 14, 716, 44),
    "Pause (13/500)": (1160, 16, 1202, 42),
}


def ink(a, box):
    x0, y0, x1, y1 = (v * 2 for v in box)
    c = a[y0:y1, x0:x1]
    bg = c[0, 0]
    m = np.abs(c - bg).max(axis=2) > 60
    ys, xs = np.where(m)
    return (x0 + xs.min()) / 2, (y0 + ys.min()) / 2, (x0 + xs.max() + 1) / 2, (y0 + ys.max() + 1) / 2


print("| text | reference ink box (l, t, r, b) | app ink box | delta |")
print("|---|---|---|---|")
for name, box in regions.items():
    r, a = ink(ref, box), ink(app, box)
    d = [round(a[i] - r[i], 1) for i in range(4)]
    print(f"| {name} | {r[0]:g}, {r[1]:g}, {r[2]:g}, {r[3]:g} | {a[0]:g}, {a[1]:g}, {a[2]:g}, {a[3]:g} | {d[0]:+g}, {d[1]:+g}, {d[2]:+g}, {d[3]:+g} |")
