#!/usr/bin/env python3
"""Compare the app's element box dump with the reference boxes for the Main frame.

usage: compare_geometry.py <reference Main.geometry.json> <dump geometry.json> [--tolerance 0.5] [--md]
Only reference elements inside the spike's scope (rail, side panel, thread header) are compared.
The reference rounds to half a pixel, so a delta of 0.25 can be rounding alone.
"""
import json
import sys

ref_path, dump_path = sys.argv[1], sys.argv[2]
tol = float(sys.argv[sys.argv.index("--tolerance") + 1]) if "--tolerance" in sys.argv else 0.5
md = "--md" in sys.argv

ref = json.load(open(ref_path))["elements"]
dump = {e["id"]: e for e in json.load(open(dump_path))}

seen = {}
rows = []
for el in ref:
    tag, label = el["tag"], el["label"]
    in_scope = el["x"] + el["w"] <= 304 or (el["y"] + el["h"] <= 58.5 and tag != "main") or tag == "main"
    if not in_scope:
        continue
    key = f"{tag}:{label}"
    seen[key] = seen.get(key, 0) + 1
    if tag in ("main", "header"):
        ident = tag
    elif tag == "span" and label == "Running":
        ident = f"{key}#{seen[key]}"
    else:
        ident = key
    rows.append((ident, el))

worst = 0.0
fails = 0
out = []
for ident, el in rows:
    got = dump.get(ident)
    if not got or "gtk" not in got:
        out.append((ident, el, None, None, "MISSING"))
        fails += 1
        continue
    g = got["gtk"]
    d = {k: round(g[k] - el[k], 2) for k in "xywh"}
    # edges matter more than width/height: compare left, top, right, bottom
    edges = {
        "l": g["x"] - el["x"],
        "t": g["y"] - el["y"],
        "r": (g["x"] + g["w"]) - (el["x"] + el["w"]),
        "b": (g["y"] + g["h"]) - (el["y"] + el["h"]),
    }
    m = max(abs(v) for v in edges.values())
    worst = max(worst, m)
    ok = m <= tol + 1e-9
    fails += 0 if ok else 1
    out.append((ident, el, g, d, "ok" if ok else f"FAIL {m:.2f}"))

if md:
    print("| element | reference x,y,w,h | app (GTK) x,y,w,h | delta x,y,w,h | worst edge |")
    print("|---|---|---|---|---|")
for ident, el, g, d, status in out:
    r = f'{el["x"]},{el["y"]},{el["w"]},{el["h"]}'
    if g is None:
        line = (ident, r, "-", "-", status)
    else:
        line = (ident, r, f'{g["x"]:g},{g["y"]:g},{g["w"]:g},{g["h"]:g}', f'{d["x"]:+g},{d["y"]:+g},{d["w"]:+g},{d["h"]:+g}', status)
    print(("| " + " | ".join(line) + " |") if md else "  ".join(f"{c:<34}" for c in line))
print()
print(f"{len(out) - fails} of {len(out)} boxes within {tol} px; worst edge delta {worst:.2f} px")
