#!/usr/bin/env python3
"""Measures the probes page from its capture and its dump. usage: analyse_probes.py <out-dir>
Prints one block per S1 question. Coverage means ink darkness (0 = paper, 1 = ink) on the black-on-white probes.
"""
import json
import math
import os
import sys

import numpy as np
from PIL import Image, ImageFont

out = sys.argv[1]
here = os.path.dirname(os.path.abspath(__file__))
fonts_dir = os.path.join(here, "..", "Spike.Linux", "Resources", "Fonts")
dump = {e["id"]: e for e in json.load(open(f"{out}/geometry.json"))}
img = np.asarray(Image.open(f"{out}/screen.png").convert("RGB")).astype(float)
cov = 1 - img.mean(axis=2) / 255


def box(i, pad=0):
    g = dump[i]["gtk"]
    x0, y0 = math.floor(g["x"]) - pad, math.floor(g["y"]) - pad
    x1, y1 = math.ceil(g["x"] + g["w"]) + pad, math.ceil(g["y"] + g["h"]) + pad
    return x0, y0, x1, y1


def crop(a, i, pad=0):
    x0, y0, x1, y1 = box(i, pad)
    return a[y0:y1, x0:x1]


def ink_bbox(c, t=0.5):
    ys, xs = np.where(c > t)
    return None if len(xs) == 0 else (int(xs.min()), int(ys.min()), int(xs.max()) + 1, int(ys.max()) + 1)


print("== A. fonts ==")
files = {"Geist400": "Geist-Regular", "Geist500": "Geist-Medium", "Geist600": "Geist-SemiBold", "Geist700": "Geist-Bold",
         "GeistMono400": "GeistMono-Regular", "GeistMono500": "GeistMono-Medium", "GeistMono600": "GeistMono-SemiBold"}
text = "Hamburgefonstiv 0123"


def stem(c):
    # mean ink coverage inside the ink bounding box: grows with weight
    b = ink_bbox(c, 0.3)
    return float(c[b[1]:b[3], b[0]:b[2]].mean())


for i in [k for k in dump if k.startswith("font:")]:
    alias = i.split(":")[1].split("+")[0]
    c = crop(cov, i)
    b = ink_bbox(c, 0.3)
    f = ImageFont.truetype(os.path.join(fonts_dir, files[alias] + ".ttf"), 32)
    m = np.asarray(f.getmask(text, mode="L")).reshape(f.getmask(text).size[::-1]) / 255.0
    eb = ink_bbox(m, 0.3)
    lab = dump[i]["label"]
    print(f'{i:22s} pango loaded "{lab["loadedFont"]}"  ink width app {b[2]-b[0]} / FreeType render of {files[alias]}.ttf {eb[2]-eb[0]}'
          f'  ink density app {stem(c):.3f} / expected {float(m[eb[1]:eb[3], eb[0]:eb[2]].mean()):.3f}')

print("== B. corner radii (best-fit radius of the drawn top-left corner) ==")


def ideal_corner(r, n=24, ss=8):
    m = np.zeros((n, n))
    for sy in range(ss):
        for sx in range(ss):
            y = (np.arange(n)[:, None] + (sy + 0.5) / ss)
            x = (np.arange(n)[None, :] + (sx + 0.5) / ss)
            inside = (x >= r) | (y >= r) | ((x - r) ** 2 + (y - r) ** 2 <= r * r)
            m += inside
    return m / (ss * ss)


for i in [k for k in dump if k.startswith("radius:") and "stroked" not in k]:
    c = crop(cov, i)[:24, :24]
    best = min(np.arange(0, 24.01, 0.25), key=lambda r: float(((ideal_corner(r) - c) ** 2).sum()))
    want = min(float(i.split(":")[1]), 20.0)
    err = float(np.abs(ideal_corner(want) - c).max())
    print(f"{i:12s} requested {i.split(':')[1]:>3s} (effective {want:g})  best fit {best:g}  max coverage error vs ideal {err:.2f}")

print("== C. strokes (ink summed across the edge = drawn thickness in px) ==")
for i in [k for k in dump if k.startswith("stroke:")]:
    g = dump[i]["gtk"]
    c = crop(cov, i, pad=2)
    h, w = c.shape
    if "box" in i:
        prof = c[:, w // 2]
        print(f"{i:26s} gtk box y={g['y']:g} h={g['h']:g}  thickness {prof.sum():.2f}  rows {[round(float(v), 2) for v in prof if v > 0.02]}")
        continue
    top = c[: h // 2, w // 2] if "ellipse" not in i and "ring" not in i else c[: h // 2, w // 2]
    left = c[h // 2, : w // 2]
    line = f"{i:26s} top edge {top.sum():.2f}  left edge {left.sum():.2f}  rows {[round(float(v), 2) for v in top if v > 0.02]}"
    if "dash" in i or i in ("stroke:border-1", "stroke:rect-1"):
        row = c[2 + int(np.argmax(c[2:6, :].sum(axis=1))), 12:-12] > 0.5
        line += f"  on/off transitions along top edge {int(np.abs(np.diff(row.astype(int))).sum())}"
    print(line)

print("== D. truncation ==")
for i in [k for k in dump if k.startswith(("trunc:", "transform:"))]:
    lab = dump[i]["label"]
    print(f'{i:18s} lines {lab["lineCount"]}  ellipsize {lab["ellipsizeMode"]}  ellipsized {lab["isEllipsized"]}  wrap {lab["wrap"]}  height {dump[i]["gtk"]["h"]:g}  shown text "{lab["text"][:24]}"')

print("== E. line height (Pango layout height, px) ==")
for i in [k for k in dump if k.startswith("lh:") and k.endswith(":1")]:
    _, mode, size, css, _ = i.split(":")
    one = dump[i]["label"]["layoutHeightPx"]
    four = dump.get(i[:-1] + "4", {}).get("label", {}).get("layoutHeightPx")
    pitch = f"{(four - one) / 3:.3f}" if four else "-"
    print(f"{mode:6s} {size:>4s}px x {css:<5s} CSS line box {float(size) * float(css):.2f}  one line {one:.3f}  pitch over 4 lines {pitch}  allocated {dump[i]['gtk']['h']:g}")

print("== F. tracking (Pango layout width, px) ==")
base = dump["track:0"]["label"]
n = len(base["text"])
for i in [k for k in dump if k.startswith("track:")]:
    lab = dump[i]["label"]
    print(f'{i:22s} lines {lab["lineCount"]}  layout width {lab["layoutWidthPx"]:.3f}  measured (allocated) width {dump[i]["gtk"]["w"]:g}  '
          f'per-character extra from allocated width {(dump[i]["gtk"]["w"] - dump["track:0"]["gtk"]["w"]) / n:.3f}  '
          + (f'from layout width {(lab["layoutWidthPx"] - base["layoutWidthPx"]) / n:.3f}' if lab["lineCount"] == 1 else "(wrapped: layout width is the longest line)"))

print("== G. spans ==")
lab = dump["span:mixed"]["label"]
print("markup:", lab["markup"])
c = crop(img, "span:mixed")


def colour_mask(c, rgb):
    r, g, b = rgb
    return (np.abs(c[:, :, 0] - r) < 90) & (np.abs(c[:, :, 1] - g) < 90) & (np.abs(c[:, :, 2] - b) < 90)


for name, rgb in (("red #ff0000", (255, 0, 0)), ("green #00a000", (0, 160, 0)), ("blue #0000ff", (0, 0, 255))):
    m = colour_mask(c, rgb)
    ys, xs = np.where(m)
    print(f"  {name}: {int(m.sum())} pixels" + (f", ink box {xs.max() - xs.min() + 1} x {ys.max() - ys.min() + 1}" if m.sum() else ""))
r = colour_mask(crop(img, "spanref:mono-12.5"), (255, 0, 0))
ys, xs = np.where(r)
print(f"  reference label (Geist Mono 12.5px, same text, red): ink box {xs.max() - xs.min() + 1} x {ys.max() - ys.min() + 1}, layout width {dump['spanref:mono-12.5']['label']['layoutWidthPx']}")
print(f"  lines {lab['lineCount']}, allocated {dump['span:mixed']['gtk']['w']:g} x {dump['span:mixed']['gtk']['h']:g}")

print("== H. path icons ==")
for i in [k for k in dump if k.startswith("path:") and "history" in k]:
    c = crop(cov, i)
    s = c.shape[0] / 24

    def at(x, y):
        yy, xx = int(y * s), int(x * s)
        return float(c[max(0, yy - 1): yy + 2, max(0, xx - 1): xx + 2].max())

    b = ink_bbox(c, 0.3)
    print(f"{i:32s} ink on the arc at (21,12): {at(21, 12):.2f}  ink on the chord at (7.5,16.5): {at(7.5, 16.5):.2f}  ink box (24-unit) {[round(v / s, 1) for v in b] if b else None}  expected about [2, 2, 22, 22]")
for i, expect in (("path:caps-round-96", "66 x 10"), ("path:caps-flat-96", "56 x 10")):
    b = ink_bbox(crop(cov, i), 0.5)
    c = crop(cov, i)
    mid = c[(b[1] + b[3]) // 2, :]
    ends = c[b[1], b[0]:b[2]]
    print(f"{i:32s} ink box {b[2] - b[0]} x {b[3] - b[1]} (expected {expect})  total ink along centre row {mid.sum():.1f}  ink along top row {ends.sum():.1f}")
for i in ("path:tint-red", "path:tint-blue"):
    c = crop(img, i).reshape(-1, 3)
    dark = c[c.min(axis=1) < 100]
    print(f"{i:32s} ink colour #%02x%02x%02x" % tuple(int(v) for v in np.median(dark, axis=0)))

print("== I. pointer-over ==")
for f in ("hover-0-away", "hover-1-over-border", "hover-2-over-path", "hover-3-away"):
    p = f"{out}/{f}.png"
    if not os.path.exists(p):
        continue
    a = np.asarray(Image.open(p).convert("RGB")).astype(float)
    x0, y0, x1, y1 = box("hover:border")
    b = a[(y0 + y1) // 2, (x0 + x1) // 2]
    pc = crop(a, "hover:path").reshape(-1, 3)
    ink = pc[pc.min(axis=1) < 100]
    print(f"{f:22s} border fill #%02x%02x%02x   path ink #%02x%02x%02x" % (tuple(int(v) for v in b) + tuple(int(v) for v in np.median(ink, axis=0))))
