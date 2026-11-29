#!/usr/bin/env python3
"""Driver for the probes page: pointer-over, drag selection and key input. usage: drive_probes.py <out-dir>"""
import json
import sys
import time

import xinput

out = sys.argv[1]
boxes = {e["id"]: e["gtk"] for e in json.load(open(f"{out}/geometry.json")) if "gtk" in e}


def centre(i):
    b = boxes[i]
    return b["x"] + b["w"] / 2, b["y"] + b["h"] / 2


# Pointer-over
xinput.move(1400, 880)
time.sleep(0.5)
xinput.capture(f"{out}/hover-0-away.png")
xinput.move(*centre("hover:border"))
time.sleep(0.8)
xinput.capture(f"{out}/hover-1-over-border.png")
xinput.move(*centre("hover:path"))
time.sleep(0.8)
xinput.capture(f"{out}/hover-2-over-path.png")
xinput.move(1400, 880)
time.sleep(0.8)
xinput.capture(f"{out}/hover-3-away.png")

# Drag selection across the two labels
for i in ("select:native", "select:stock"):
    b = boxes[i]
    y = b["y"] + b["h"] / 2
    xinput.drag(b["x"] + 4, y, b["x"] + b["w"] - 30, y)
    time.sleep(0.4)
xinput.capture(f"{out}/selection.png")

# Keys: a, Enter, b, Shift+Enter, c, Ctrl+K, Ctrl+Shift+P
for i in ("keys:editor-hooked", "keys:editor-stock", "keys:entry-stock"):
    xinput.click(*centre(i))
    time.sleep(0.3)
    xinput.key("a")
    xinput.key("Return")
    xinput.key("b")
    xinput.key("Return", ("Shift",))
    xinput.key("c")
    xinput.key("k", ("Control",))
    xinput.key("p", ("Control", "Shift"))
    time.sleep(0.3)
xinput.capture(f"{out}/keys.png")
time.sleep(0.5)
