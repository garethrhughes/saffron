#!/usr/bin/env python3
"""S6 driver: real synthetic input, isolated (Xvfb + kwin_x11). usage: drive_s6.py <out-dir>. Writes <out-dir>/s6.json."""
import json
import os
import re
import subprocess
import sys
import time

from PIL import Image

import xinput

out = sys.argv[1]
boxes = {e["id"]: e["gtk"] for e in json.load(open(f"{out}/geometry.json")) if "gtk" in e}
R = {}


def sh(*a):
    return subprocess.run(a, capture_output=True, text=True).stdout


def origin():
    info = sh("xwininfo", "-name", "Saffron spike")
    g = dict(re.findall(r"(Absolute upper-left X|Absolute upper-left Y):\s+(-?\d+)", info))
    return int(g["Absolute upper-left X"]), int(g["Absolute upper-left Y"])


OX, OY = origin()


def pt(i, fx=0.5, fy=0.5):
    b = boxes[i]
    return OX + b["x"] + b["w"] * fx, OY + b["y"] + b["h"] * fy


def lines(since=0):
    return open(f"{out}/events.log").read().splitlines()[since:]


def mark():
    return len(lines())


def events(since, needle):
    return [l.split(" ", 1)[1] for l in lines(since) if needle in l and " status " not in l]


def status():
    s = [l for l in lines() if " status " in l]
    return s[-1].split(" status ", 1)[1] if s else ""


def field(name):
    m = re.search(name + r"=(.*?)(?= \w+=|$)", status())
    return m.group(1) if m else None


def shot(name):
    xinput.capture(f"{out}/{name}.png")
    return Image.open(f"{out}/{name}.png").convert("RGB")


def px(img, x, y):
    return "#%02x%02x%02x" % img.getpixel((int(round(x)), int(round(y))))


def hexrgb(h):
    return tuple(int(h[i:i + 2], 16) for i in (1, 3, 5))


def mix(a, b, t):
    a, b = hexrgb(a), hexrgb(b)
    return "#%02x%02x%02x" % tuple(int(round(a[i] * (1 - t) + b[i] * t)) for i in range(3))


SURFACE, RAISED, INK, ACCENT, PRIMARY, ALT, BORDER, SECONDARY = "#282c34", "#3e4451", "#d7dce5", "#61afef", "#4874c8", "#21252b", "#3e4451", "#9da5b4"


def fill_point(i):  # inside the control, clear of the label
    b = boxes[i]
    return OX + b["x"] + 4, OY + b["y"] + b["h"] / 2


def cmd(text, wait=0.5):
    open(f"{out}/cmd", "w").write(text)
    time.sleep(wait)


time.sleep(0.8)
xinput.move(OX + 1200, OY + 400)
time.sleep(0.4)
img = shot("s6-0-rest")
R["rest"] = {i: {"fill": px(img, *fill_point(i))} for i in ("btn:raised", "btn:raised-disabled", "btn:ghost-text", "button:developer", "button:Send", "entry:field")}
R["rest"]["expected"] = {"btn:raised": RAISED, "btn:raised-disabled": mix(SURFACE, RAISED, 0.5), "btn:ghost-text": SURFACE, "button:developer": ALT, "button:Send": PRIMARY, "entry:field": ALT}

# --- 1. Button states -------------------------------------------------------------------------------------------
states = {}
for i, hover, pressed in (("btn:raised", mix(RAISED, INK, 0.08), mix(RAISED, INK, 0.16)), ("btn:ghost-text", mix(SURFACE, INK, 0.08), mix(SURFACE, INK, 0.16)),
                          ("button:developer", mix(ALT, INK, 0.08), mix(ALT, INK, 0.16)), ("button:Send", mix(PRIMARY, "#ffffff", 0.10), mix(PRIMARY, "#000000", 0.12))):
    xinput.move(*pt(i))
    time.sleep(0.05)
    early = px(shot("tmp"), *fill_point(i))
    time.sleep(0.5)
    settled = px(shot(f"s6-hover-{i.split(':')[1].replace(' ', '-')}"), *fill_point(i))
    xinput.button(1, True)
    time.sleep(0.25)
    down = px(shot(f"s6-pressed-{i.split(':')[1].replace(' ', '-')}"), *fill_point(i))
    n = mark()
    xinput.button(1, False)
    time.sleep(0.3)
    states[i] = {"hover 50 ms after entering": early, "hover settled": settled, "hover expected": hover, "pressed": down, "pressed expected": pressed, "clicked": events(n, "clicked")}
    xinput.move(OX + 1200, OY + 400)
    time.sleep(0.3)
n = mark()
xinput.move(*pt("btn:raised-disabled"))
time.sleep(0.4)
dis_hover = px(shot("s6-hover-disabled"), *fill_point("btn:raised-disabled"))
xinput.click(*pt("btn:raised-disabled"))
states["btn:raised-disabled"] = {"hover": dis_hover, "rest": R["rest"]["btn:raised-disabled"]["fill"], "clicked": events(n, "clicked")}
R["buttonStates"] = states
os.remove(f"{out}/tmp.png")

# --- 1b. Keyboard: focus, Tab order, Space and Enter ---------------------------------------------------------------
xinput.click(*pt("entry:field"))
time.sleep(0.3)
order = [field("focus")]
for _ in range(9):
    xinput.key("Tab")
    time.sleep(0.2)
    order.append(field("focus"))
xinput.key("Tab", ("Shift",))
time.sleep(0.2)
R["tabOrder (starting in the entry, 9 x Tab)"] = order
R["afterShiftTab"] = field("focus")

# walk to the raised button with Shift+Tab from the entry, then activate with Space and Enter
xinput.click(*pt("entry:field"))
back = []
for _ in range(6):
    xinput.key("Tab", ("Shift",))
    time.sleep(0.2)
    back.append(field("focus"))
    if back[-1] == "btn:raised":
        break
R["shiftTabFromEntry"] = back
img = shot("s6-focus-ring-button")
b = boxes["btn:raised"]
R["focusRingButton"] = {"focus": field("focus"), "pixel 1 px outside the left edge": px(img, OX + b["x"] - 1, OY + b["y"] + b["h"] / 2),
                        "pixel 2 px outside": px(img, OX + b["x"] - 2, OY + b["y"] + b["h"] / 2), "pixel 3 px outside": px(img, OX + b["x"] - 3, OY + b["y"] + b["h"] / 2),
                        "expected ring": mix(SURFACE, ACCENT, 0.35), "background": SURFACE}
n = mark()
xinput.key(" ")
time.sleep(0.3)
space = events(n, "clicked")
n = mark()
xinput.key("Return")
time.sleep(0.3)
R["keyboardActivation"] = {"Space": space, "Enter": events(n, "clicked")}
# a content button (Send) by keyboard
xinput.click(*pt("editor:composer"))
seq = []
for _ in range(6):
    xinput.key("Tab")
    time.sleep(0.2)
    seq.append(field("focus"))
    if seq[-1] == "button:Send":
        break
R["composerTextAfterTabs"] = field("composerText")
n = mark()
xinput.key(" ")
time.sleep(0.3)
R["keyboardActivation"]["tab from composer"] = seq
R["keyboardActivation"]["Space on Send (content button)"] = events(n, "clicked")
shot("s6-focus-ring-send")

# --- 2. Entry -----------------------------------------------------------------------------------------------------
b = boxes["entry:field"]
rest = Image.open(f"{out}/s6-0-rest.png").convert("RGB")
cols = {}
for x in range(int(b["x"]) + 8, int(b["x"]) + 150):
    for y in range(int(b["y"]) + 8, int(b["y"] + b["h"]) - 8):
        c = rest.getpixel((OX + x, OY + y))
        cols[c] = cols.get(c, 0) + 1
brightest = max(cols, key=lambda c: sum(c))
entry = {"placeholder brightest ink": "#%02x%02x%02x" % brightest, "placeholder role (text-secondary)": SECONDARY}
xinput.click(*pt("entry:field"))
time.sleep(0.4)
img = shot("s6-entry-focused")
entry["focus ring"] = {"border pixel": px(img, OX + b["x"], OY + b["y"] + b["h"] / 2), "border expected (accent)": ACCENT,
                       "1 px outside": px(img, OX + b["x"] - 1, OY + b["y"] + b["h"] / 2), "2 px outside": px(img, OX + b["x"] - 2, OY + b["y"] + b["h"] / 2),
                       "3 px outside": px(img, OX + b["x"] - 3, OY + b["y"] + b["h"] / 2), "expected ring": mix(SURFACE, ACCENT, 0.35)}
xinput.text("abc")
# GTK's built-in compose: Ctrl+Shift+U, hex code point, space
xinput.key("u", ("Control", "Shift"))
xinput.text("e9")
xinput.key(" ")
time.sleep(0.3)
entry["text after typing abc and composing U+00E9"] = field("entryText")
xinput.key("a", ("Control",))
time.sleep(0.3)
img = shot("s6-entry-selection")
sel = {}
for x in range(int(b["x"]) + 11, int(b["x"]) + 40):
    c = img.getpixel((OX + x, OY + int(b["y"]) + 9))
    sel[c] = sel.get(c, 0) + 1
entry["selection fill"] = "#%02x%02x%02x" % max(sel, key=sel.get)
entry["selection expected (accent 28% over surface-alt)"] = mix(ALT, ACCENT, 0.28)
entry["selection reported by MAUI (cursor+length)"] = field("entrySel")
n = mark()
xinput.key("End")
xinput.key("Return")
time.sleep(0.3)
entry["Completed on Enter"] = events(n, "completed")
R["entry"] = entry

# --- 3. Editor / composer -------------------------------------------------------------------------------------------
ed = {"placeholder visible when empty": field("placeholder"), "rest": {"scrollH": field("scrollH"), "composerBox": field("composerBox")}}
xinput.click(*pt("editor:composer"))
time.sleep(0.3)
xinput.key("a")
time.sleep(0.2)
ed["placeholder visible after typing"] = field("placeholder")
n = mark()
xinput.key("Return")
time.sleep(0.2)
ed["Enter"] = {"log": events(n, "SEND"), "text": field("composerText")}
xinput.key("b")
xinput.key("Return", ("Shift",))
xinput.key("c")
time.sleep(0.3)
ed["Shift+Enter"] = {"text": field("composerText"), "scrollH": field("scrollH"), "composerBox": field("composerBox")}
n = mark()
xinput.key("Return", ("Control",))
time.sleep(0.2)
ed["Ctrl+Enter"] = {"log": events(n, "SEND"), "text": field("composerText")}
shot("s6-composer-two-lines")
# clipboard and undo
cmd("clear-composer")
xinput.click(*pt("editor:composer"))
xinput.text("hello")
xinput.key("a", ("Control",))
xinput.key("c", ("Control",))
xinput.key("End")
xinput.key("v", ("Control",))
time.sleep(0.3)
ed["Ctrl+A, Ctrl+C, End, Ctrl+V"] = field("composerText")
xinput.key("z", ("Control",))
time.sleep(0.3)
ed["then Ctrl+Z"] = field("composerText")
xinput.key("z", ("Control", "Shift"))
time.sleep(0.3)
ed["then Ctrl+Shift+Z"] = field("composerText")
xinput.key("a", ("Control",))
time.sleep(0.2)
img = shot("s6-composer-selection")
eb = boxes["editor:composer"]
sel = {}
for x in range(int(eb["x"]) + 3, int(eb["x"]) + 30):
    for y in range(int(eb["y"]) + 2, int(eb["y"]) + 20):
        c = img.getpixel((OX + x, OY + y))
        sel[c] = sel.get(c, 0) + 1
ed["selection fill"] = "#%02x%02x%02x" % max(sel, key=sel.get)
ed["selection expected"] = mix(ALT, ACCENT, 0.28)
xinput.key("x", ("Control",))
time.sleep(0.3)
ed["Ctrl+A, Ctrl+X"] = field("composerText")
xinput.key("v", ("Control",))
time.sleep(0.3)
ed["Ctrl+V"] = field("composerText")
cmd("clear-composer")
cmd("clipboard-multiline")
xinput.click(*pt("editor:composer"))
xinput.key("v", ("Control",))
time.sleep(0.5)
ed["paste of three lines"] = {"text": field("composerText"), "scrollH": field("scrollH"), "textViewH": field("textViewH"), "composerBox": field("composerBox"), "vadj value/upper/page": field("vadj")}
shot("s6-composer-pasted")

# growth, line by line, to past the maximum
cmd("clear-composer")
xinput.click(*pt("editor:composer"))
growth = []
for i in range(1, 10):
    xinput.text("line", pause=0.03)
    time.sleep(0.25)
    growth.append({"lines": i, "scrollH": field("scrollH"), "textViewH": field("textViewH"), "composerBox": field("composerBox"), "vadj value/upper/page": field("vadj")})
    xinput.key("Return", ("Shift",), pause=0.05)
ed["growth"] = growth
shot("s6-composer-at-max")
# what one keystroke costs, short text then long text
cmd("clear-composer")
xinput.click(*pt("editor:composer"))
xinput.text("the quick brown fox jumps over the lazy dog ", pause=0.03)
time.sleep(0.3)
n = mark()
cmd("costs")
ed["cost per keystroke, 44 characters on one line"] = events(n, "costs")
cmd("clear-composer")
xinput.click(*pt("editor:composer"))
for _ in range(12):
    xinput.text("the quick brown fox jumps over the lazy dog ", pause=0.012)
    xinput.key("Return", ("Shift",), pause=0.012)
time.sleep(0.4)
n = mark()
cmd("costs")
ed["cost per keystroke, 540 characters over 12 lines (scrolling)"] = events(n, "costs")
ed["final"] = {"scrollH": field("scrollH"), "vadj value/upper/page": field("vadj")}
R["editor"] = ed
R["native"] = [l.split(" native ", 1)[1] for l in lines() if " native " in l]
R["cssErrors"] = [l for l in lines() if "CSS PARSE ERROR" in l]
cmd("css")
json.dump(R, open(f"{out}/s6.json", "w"), indent=1, ensure_ascii=False)
