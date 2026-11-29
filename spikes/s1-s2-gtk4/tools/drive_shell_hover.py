#!/usr/bin/env python3
"""Pointer-over on a rail button whose PointerOver state is declared in XAML. usage: drive_shell_hover.py <out-dir>"""
import json
import sys
import time

from PIL import Image

import xinput

out = sys.argv[1]
box = {e["id"]: e["gtk"] for e in json.load(open(f"{out}/geometry.json"))}["button:Workflows"]
probe = (int(box["x"] + 5), int(box["y"] + box["h"] / 2))


def sample(name):
    xinput.capture(f"{out}/{name}.png")
    return "#%02x%02x%02x" % Image.open(f"{out}/{name}.png").convert("RGB").getpixel(probe)


xinput.move(700, 500)
time.sleep(0.6)
print("away:", sample("rail-hover-0-away"))
xinput.move(box["x"] + box["w"] / 2, box["y"] + box["h"] / 2)
time.sleep(0.05)
print("50 ms after entering:", sample("rail-hover-1-entering"))
time.sleep(0.7)
print("over:", sample("rail-hover-2-over"))
xinput.move(700, 500)
time.sleep(0.7)
print("away again:", sample("rail-hover-3-away"))
