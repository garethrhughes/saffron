#!/usr/bin/env python3
"""S6 geometry: restyled controls against the current reference boxes. usage: compare_s6.py <design/reference dir> <dump geometry.json>
Tolerance: 0.5 px on left, top and right edges and on width; 1 px on height and bottom (the owner's Linux tolerance)."""
import json
import sys

ref_dir, dump_path = sys.argv[1], sys.argv[2]
dump = {e["id"]: e["gtk"] for e in json.load(open(dump_path)) if "gtk" in e}


def ref(frame, tag, label):
    for e in json.load(open(f"{ref_dir}/{frame}.geometry.json"))["elements"]:
        if e["tag"] == tag and e["label"] == label:
            return e
    raise KeyError(label)


rows = [  # (what, frame, tag, label, dump id, compare position too?)
    ("Composer text input", "Main", "input", "#dr-msg", "input:#dr-msg", True),
    ("Chip: developer", "Main", "button", "developer", "button:developer", True),
    ("Chip: sonnet (mono)", "Main", "button", "sonnet", "button:sonnet", True),
    ("Chip: Ask before edits", "Main", "button", "Ask before edits", "button:Ask before edits", True),
    ("Primary: Send", "Main", "button", "Send", "button:Send", True),
    ("Raised: Pause (size only)", "Main", "button", "Pause", "btn:raised", False),
    ("Field: bordered input (size only)", "Providers", "input", "#pv-profile", "entry:field", False),
]
print("| control | reference x, y, w, h | app (GTK) x, y, w, h | delta | verdict |")
print("|---|---|---|---|---|")
ok_all = 0
for what, frame, tag, label, ident, position in rows:
    r, g = ref(frame, tag, label), dump[ident]
    d = {k: g[k] - r[k] for k in "xywh"}
    checks = [abs(d["w"]) <= 0.5 + 1e-9, abs(d["h"]) <= 1 + 1e-9]
    if position:
        checks += [abs(d["x"]) <= 0.5 + 1e-9, abs(d["y"]) <= 0.5 + 1e-9, abs(d["x"] + d["w"]) <= 0.5 + 1e-9, abs(d["y"] + d["h"]) <= 1 + 1e-9]
    ok = all(checks)
    ok_all += ok
    rs = f'{r["x"]:g}, {r["y"]:g}, {r["w"]:g}, {r["h"]:g}' if position else f'-, -, {r["w"]:g}, {r["h"]:g}'
    gs = f'{g["x"]:g}, {g["y"]:g}, {g["w"]:g}, {g["h"]:g}' if position else f'-, -, {g["w"]:g}, {g["h"]:g}'
    ds = (f'{d["x"]:+.2g}, {d["y"]:+.2g}, ' if position else "-, -, ") + f'{d["w"]:+.2g}, {d["h"]:+.2g}'
    print(f"| {what} | {rs} | {gs} | {ds} | {'ok' if ok else 'FAIL'} |")
print()
print(f"{ok_all} of {len(rows)} within tolerance")
