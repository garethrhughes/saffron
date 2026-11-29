#!/usr/bin/env python3
"""Window-decoration tests with real synthetic input, isolated: Xvfb + kwin_x11 + the app on the X11 backend.
usage: drive_deco_x11.py <out-dir>      (run through run-headless.sh with WM=kwin_x11)
Writes <out-dir>/deco-x11.json and screenshots."""
import json
import os
import re
import subprocess
import sys
import time

import xinput

out = sys.argv[1]
mode = os.environ.get("SPIKE_DECO", "ssd")
boxes = {e["id"]: e["gtk"] for e in json.load(open(f"{out}/geometry.json")) if "gtk" in e}
result = {"mode": mode}


def sh(*args):
    return subprocess.run(args, capture_output=True, text=True).stdout


def win():
    info = sh("xwininfo", "-name", "Saffron spike")
    g = {k: int(v) for k, v in re.findall(r"(Absolute upper-left X|Absolute upper-left Y|Width|Height):\s+(-?\d+)", info)}
    return {"x": g["Absolute upper-left X"], "y": g["Absolute upper-left Y"], "w": g["Width"], "h": g["Height"]}


def props():
    text = sh("xprop", "-name", "Saffron spike", "_NET_FRAME_EXTENTS", "_GTK_FRAME_EXTENTS", "_MOTIF_WM_HINTS", "_NET_WM_STATE", "_NET_WM_ALLOWED_ACTIONS")
    return [line.strip() for line in text.splitlines()]


def log_lines(since=0):
    return open(f"{out}/events.log").read().splitlines()[since:]


def log_len():
    return len(open(f"{out}/events.log").read().splitlines())


def status():
    lines = [line for line in log_lines() if " status " in line]
    return lines[-1].split(" status ", 1)[1] if lines else ""


def content_offset():
    # where the app's content origin sits inside the X window (client-side shadow margin, if any)
    m = re.search(r"surfaceOffset=(-?\d+),(-?\d+)", status())
    return (int(m.group(1)), int(m.group(2))) if m else (0, 0)


def at(box_id, fx=0.5, fy=0.5):
    w = win()
    ox, oy = content_offset()
    b = boxes[box_id]
    return w["x"] + ox + b["x"] + b["w"] * fx, w["y"] + oy + b["y"] + b["h"] * fy


def header_blank():
    w = win()
    ox, oy = content_offset()
    return w["x"] + ox + 1000, w["y"] + oy + 28


time.sleep(1.0)
result["window"] = win()
result["xprop"] = props()
result["status"] = status()
result["facts"] = [line.split(" deco facts: ", 1)[1] for line in log_lines() if " deco facts: " in line]
xinput.capture(f"{out}/x11-0-initial.png")

if mode in ("empty", "late", "undecorated"):
    # 1. drag by the header
    before = win()
    x, y = header_blank()
    xinput.drag(x, y, x + 150, y + 90)
    time.sleep(0.5)
    after = win()
    result["dragHeader"] = {"before": before, "after": after, "moved": [after["x"] - before["x"], after["y"] - before["y"]]}

    # 1b. drag by the top of the rail and by the side panel title
    for name, box_id in (("dragRail", "nav:Destinations"), ("dragPanelTitle", "p:Workspace")):
        before = win()
        ox, oy = content_offset()
        b = boxes[box_id]
        x, y = (before["x"] + ox + b["x"] + b["w"] / 2, before["y"] + oy + (4 if box_id.startswith("nav") else b["y"] + b["h"] / 2))
        xinput.drag(x, y, x - 60, y - 40)
        time.sleep(0.5)
        after = win()
        result[name] = {"moved": [after["x"] - before["x"], after["y"] - before["y"]]}

    # 2. a control inside the drag region still clicks, and does not move the window
    n = log_len()
    before = win()
    xinput.click(*at("button:Pause"))
    time.sleep(0.4)
    x, y = at("button:Pause")
    xinput.drag(x, y, x + 60, y + 30)
    time.sleep(0.4)
    after = win()
    result["clickPause"] = {"taps": [line for line in log_lines(n) if " tap " in line], "movedByDragOnButton": [after["x"] - before["x"], after["y"] - before["y"]]}

    # 3. double-click maximises, again restores
    n = log_len()
    before = win()
    xinput.double_click(*header_blank())
    time.sleep(0.8)
    maxed = win()
    max_state = [line for line in props() if "_NET_WM_STATE" in line]
    xinput.capture(f"{out}/x11-1-maximized.png")
    xinput.double_click(*header_blank())
    time.sleep(0.8)
    restored = win()
    result["doubleClick"] = {"before": before, "maximized": maxed, "state": max_state, "restored": restored, "log": [line for line in log_lines(n) if "drag-region" in line]}

    # 4. right-click: window menu
    n = log_len()
    tree_before = sh("xwininfo", "-root", "-tree").count("\n")
    xinput.click(*header_blank(), n=3)
    time.sleep(0.8)
    xinput.capture(f"{out}/x11-2-window-menu.png")
    tree_after = sh("xwininfo", "-root", "-tree").count("\n")
    xinput.key("Escape")
    time.sleep(0.4)
    result["rightClick"] = {"log": [line for line in log_lines(n) if "drag-region" in line], "newXWindowsWhileMenuOpen": tree_after - tree_before}

def visible():
    w = win()
    ox, oy = content_offset()
    m = re.search(r"window=(\d+)x(\d+)", status())
    return w["x"] + ox, w["y"] + oy, int(m.group(1)), int(m.group(2))


if mode in ("empty", "late"):
    # 5. GTK's own window buttons, by real clicks. They sit 20 px in from the right edge, 30 px each.
    open(f"{out}/cmd", "w").write("controls?")
    time.sleep(0.4)
    result["controls"] = [line.split(" command: ", 1)[1] for line in log_lines() if " command: controls" in line][-1:]

    def control(index):
        vx, vy, vw, vh = visible()
        return vx + vw - 20 - 90 + 30 * index + 15, vy + 28

    def maximized():
        return "MAXIMIZED_VERT" in " ".join(props())

    clicks_to_maximise = 0
    while not maximized() and clicks_to_maximise < 3:
        xinput.click(*control(1))
        clicks_to_maximise += 1
        time.sleep(0.8)
    st_max = [line for line in props() if "_NET_WM_STATE" in line]
    xinput.capture(f"{out}/x11-3-maximized-by-button.png")
    clicks_to_restore = 0
    while maximized() and clicks_to_restore < 3:
        xinput.click(*control(1))
        clicks_to_restore += 1
        time.sleep(0.8)
    st_restored = [line for line in props() if "_NET_WM_STATE" in line]
    xinput.click(*control(0))  # minimise
    time.sleep(0.8)
    st_min = [line for line in props() if "_NET_WM_STATE" in line]
    result["buttons"] = {"clicksNeededToMaximise": clicks_to_maximise, "afterMaximise": st_max, "clicksNeededToRestore": clicks_to_restore,
                         "afterRestore": st_restored, "afterMinimise": st_min}
    wid = re.search(r"Window id: (0x[0-9a-f]+)", sh("xwininfo", "-name", "Saffron spike")).group(1)
    xinput._x.XMapRaised.argtypes = [xinput.ctypes.c_void_p, xinput.ctypes.c_ulong]
    xinput._x.XMapRaised(xinput._d, int(wid, 16))
    xinput._x.XSync(xinput._d, 0)
    time.sleep(1.0)

if mode != "headerbar":
    # 6. resize from every edge and corner: press `inset` px from the visible edge, drag 40 px outwards.
    edges = {"top": (0.5, 0, 0, -1), "bottom": (0.5, 1, 0, 1), "left": (0, 0.5, -1, 0), "right": (1, 0.5, 1, 0),
             "top-left": (0, 0, -1, -1), "top-right": (1, 0, 1, -1), "bottom-left": (0, 1, -1, 1), "bottom-right": (1, 1, 1, 1)}
    resize = {}
    for inset_name, inset in (("4 px outside the visible edge", -4), ("2 px inside the visible edge", 2)):
        per = {}
        for name, (fx, fy, dx, dy) in edges.items():
            vx, vy, vw, vh = visible()
            x = vx + (vw - 1) * fx - dx * inset
            y = vy + (vh - 1) * fy - dy * inset
            xinput.drag(x, y, x + dx * 40, y + dy * 40)
            time.sleep(0.5)
            _, _, nw, nh = visible()
            per[name] = [nw - vw, nh - vh]
        resize[inset_name] = per
    result["resizeGrowth (width, height) after a 40 px outward drag"] = resize
    result["afterResize"] = {"window": win(), "status": status()}

if mode in ("empty", "late"):
    # 7. snap: drag the header to the left screen edge
    before = win()
    vx, vy, vw, vh = visible()
    x, y = vx + vw / 2, vy + 28
    xinput.move(x, y)
    xinput.button(1, True)
    for i in range(1, 31):
        xinput.move(x + (0 - x) * i / 30, y + (500 - y) * i / 30, 0.02)
    time.sleep(0.6)
    xinput.button(1, False)
    time.sleep(0.8)
    snapped = win()
    result["snapLeft"] = {"before": before, "after": snapped, "status": status()}
    xinput.capture(f"{out}/x11-4-snapped.png")
    vx, vy, vw, vh = visible()
    x, y = vx + vw / 2, vy + 28
    xinput.drag(x, y, x + 400, y + 150)
    time.sleep(0.8)
    result["snapLeft"]["afterDragOut"] = win()

    # 8. close, by a real click on GTK's close button
    n = log_len()
    xinput.click(*control(2))
    time.sleep(1.0)
    result["buttons"]["afterClose"] = {"log": [line for line in log_lines(n) if "close-request" in line], "windowStillThere": "Saffron spike" in sh("xwininfo", "-root", "-tree")}

json.dump(result, open(f"{out}/deco-x11.json", "w"), indent=1)
