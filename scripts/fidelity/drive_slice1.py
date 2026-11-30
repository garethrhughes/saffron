#!/usr/bin/env python3
"""Drives the slice 1 window with synthetic input and reads it back over AT-SPI, inside the isolated session only.

Run through run-headless.sh, never directly:

  GTK_A11Y=atspi WM=kwin_x11 SCREEN_W=1700 SCREEN_H=1100 \
    AFTER_READY='python3 scripts/fidelity/drive_slice1.py "$OUT" main' \
    scripts/fidelity/run-headless.sh <out-dir> --fidelity-fixture first-run

Scenarios: "main" (accessibility tree, Tab order, composer keys, token entry, start, pause, follow-up,
events, delete, button states, drag, maximise, close) and "minimise". Writes <out-dir>/drive.json and
captures beside it; exits non-zero when a check fails.
"""
import json
import os
import re
import subprocess
import sys
import time

if os.environ.get("SAFFRON_FIDELITY_INNER") != "1":
    sys.exit("drive_slice1: run this through scripts/fidelity/run-headless.sh; it sends synthetic input")

import gi  # noqa: E402

gi.require_version("Atspi", "2.0")
from gi.repository import Atspi  # noqa: E402
from PIL import Image  # noqa: E402

import xinput  # noqa: E402

OUT = sys.argv[1]
SCENARIO = sys.argv[2] if len(sys.argv) > 2 else "main"
APP_PID = int(os.environ.get("APP_PID", "0"))
INTERACTIVE = ("push button", "button", "text", "entry", "password text", "toggle button")
checks = []
record = {"scenario": SCENARIO, "checks": checks}


def check(name, ok, detail=""):
    checks.append({"check": name, "ok": bool(ok), "detail": str(detail)})
    print(("ok   " if ok else "FAIL ") + name + (f": {detail}" if detail and not ok else ""))


def sh(*args):
    return subprocess.run(args, capture_output=True, text=True).stdout


def window_id():
    """The app's own window: the one titled Saffron at the design size or larger, not the window manager's frame."""
    best = None
    for line in sh("xwininfo", "-root", "-tree").splitlines():
        found = re.match(r'\s*(0x[0-9a-f]+) "Saffron": \(.*?\)\s+(\d+)x(\d+)', line)
        if found and int(found.group(2)) >= 900:
            area = int(found.group(2)) * int(found.group(3))
            if best is None or area < best[0]:
                # The window manager's frame carries the same title and is larger by its shadow.
                best = (area, found.group(1))
    return best[1] if best else None


def window():
    wid = window_id()
    info = sh("xwininfo", "-id", wid) if wid else ""
    found = dict(re.findall(r"(Absolute upper-left X|Absolute upper-left Y|Width|Height|Map State):\s+(\S+)", info))
    return found


def frame_extents():
    """Left and top of the invisible margin a window that draws its own frame keeps for its shadow."""
    wid = window_id()
    found = re.search(r"_GTK_FRAME_EXTENTS\(CARDINAL\) = (\d+), (\d+), (\d+), (\d+)", sh("xprop", "-id", wid, "_GTK_FRAME_EXTENTS") if wid else "")
    return (int(found.group(1)), int(found.group(3))) if found else (0, 0)


def origin():
    """Where the window's content starts on the screen."""
    found = window()
    left, top = frame_extents()
    return int(found.get("Absolute upper-left X", 0)) + left, int(found.get("Absolute upper-left Y", 0)) + top


def app():
    desktop = Atspi.get_desktop(0)
    for index in range(desktop.get_child_count()):
        child = desktop.get_child_at_index(index)
        if child is not None and "affron" in (child.get_name() or ""):
            return child
    return None


def walk(node=None, depth=0):
    node = node or app()
    if node is None:
        return
    try:
        yield node, depth
        for index in range(node.get_child_count()):
            child = node.get_child_at_index(index)
            if child is not None:
                yield from walk(child, depth + 1)
    except Exception:  # noqa: BLE001  a node can go away while the tree is read
        return


def describe(node):
    states = node.get_state_set()
    return {
        "role": node.get_role_name(), "name": node.get_name() or "", "description": node.get_description() or "",
        "focusable": states.contains(Atspi.StateType.FOCUSABLE), "focused": states.contains(Atspi.StateType.FOCUSED),
        "sensitive": states.contains(Atspi.StateType.SENSITIVE), "showing": states.contains(Atspi.StateType.SHOWING),
    }


def nodes(showing=True):
    found = []
    for node, _ in walk():
        try:
            entry = describe(node)
        except Exception:  # noqa: BLE001
            continue
        if not showing or entry["showing"]:
            found.append((node, entry))
    return found


def find(name, roles=INTERACTIVE):
    for node, entry in nodes():
        if entry["name"] == name and entry["role"] in roles:
            return node
    return None


def has_label(text):
    return any(entry["name"] == text for _, entry in nodes() if entry["role"] in ("label", "static", "text"))


def has_label_starting(text):
    return any(entry["name"].startswith(text) for _, entry in nodes() if entry["role"] in ("label", "static", "text"))


def focused():
    for _, entry in nodes():
        if entry["focused"] and entry["role"] != "frame" and entry["role"] != "window":
            return entry
    return None


def centre(node):
    # GTK 4 reports extents relative to its window on X11, whatever coordinate type is asked for.
    box = node.get_extents(Atspi.CoordType.WINDOW)
    ox, oy = origin()
    return ox + box.x + box.width / 2, oy + box.y + box.height / 2


def click(name, roles=INTERACTIVE):
    node = find(name, roles)
    if node is None:
        return False
    xinput.click(*centre(node))
    time.sleep(0.4)
    return True


def tab_to(name, limit=60):
    """Presses Tab until the element called name has keyboard focus. Returns how many presses it took, or -1."""
    for presses in range(limit):
        now = focused()
        if now is not None and now["name"] == name:
            return presses
        xinput.key("Tab")
        time.sleep(0.08)
    return -1


def text_of(name):
    node = find(name, ("text", "entry", "password text"))
    if node is None:
        return None
    try:
        return Atspi.Text.get_text(node, 0, Atspi.Text.get_character_count(node))
    except Exception:  # noqa: BLE001
        return None


def shot(name):
    path = f"{OUT}/{name}.png"
    xinput.capture(path)
    return path


def pixel(path, x, y):
    """The colour at a point given in window coordinates, like every other position here."""
    ox, oy = origin()
    with Image.open(path) as image:
        return "#%02x%02x%02x" % image.convert("RGB").getpixel((int(ox + x), int(oy + y)))


def window_centre(node):
    box = node.get_extents(Atspi.CoordType.WINDOW)
    return box.x + box.width / 2, box.y + box.height / 2


def wait_for(condition, seconds=6.0):
    end = time.time() + seconds
    while time.time() < end:
        if condition():
            return True
        time.sleep(0.2)
    return False


def scenario_main():
    time.sleep(1.0)
    tree = [entry for _, entry in nodes()]
    record["accessibility"] = [entry for entry in tree if entry["role"] in INTERACTIVE]
    unnamed = [entry for entry in record["accessibility"] if not entry["name"]]
    check("every interactive element has a role and a name", not unnamed, unnamed)
    for name in ("New thread", "Workspace", "Workflows", "Agents and skills", "Run history", "Settings", "Toggle side panel",
                 "Search threads, agents and commands", "Minimise", "Maximise", "Close", "Start thread", "Task", "Scratchpad"):
        check(f"accessible: {name}", find(name) is not None)

    # Tab order, from wherever focus starts.
    order = []
    for _ in range(30):
        xinput.key("Tab")
        time.sleep(0.08)
        now = focused()
        order.append(now["name"] if now else None)
    record["tabOrder"] = order
    check("Tab reaches the rail, the composer and Start thread", all(name in order for name in ("New thread", "Settings", "Task", "Start thread")), order)
    check("Tab wraps round", len(order) > len(set(order)), order)
    xinput.key("Tab", modifiers=("Shift",))
    time.sleep(0.1)
    back = focused()
    check("Shift+Tab goes back", back is not None and len(order) > 1 and back["name"] == order[-2], (back, order[-2:]))

    # Hover, pressed and focus looks on a rail button (PLACEHOLDER states, DQ-7).
    target = find("Workflows")
    x, y = window_centre(target)
    sx, sy = centre(target)
    xinput.move(5, 5)
    rest = pixel(shot("state-rest"), x - 15, y - 12)
    xinput.move(sx, sy)
    time.sleep(0.2)
    hover = pixel(shot("state-hover"), x - 15, y - 12)
    xinput.button(1, True)
    time.sleep(0.2)
    pressed = pixel(shot("state-pressed"), x - 15, y - 12)
    xinput.move(5, 5)
    xinput.button(1, False)
    record["railButtonStates"] = {"rest": rest, "hover": hover, "pressed": pressed}
    check("hover draws a wash", hover != rest, record["railButtonStates"])
    check("pressed draws a stronger wash", pressed not in (rest, hover), record["railButtonStates"])
    presses = tab_to("Workflows")
    ring = pixel(shot("state-focus"), x - 20, y)
    record["focusRing"] = {"tabPresses": presses, "outsideEdge": ring, "rest": pixel(f"{OUT}/state-rest.png", x - 20, y)}
    check("keyboard focus draws a ring outside the button", presses >= 0 and ring != record["focusRing"]["rest"], record["focusRing"])
    xinput.key(" ")
    time.sleep(0.5)
    check("Space activates the focused button", has_label("Not built yet."))
    check("Tab reaches Workspace", tab_to("Workspace") >= 0)
    xinput.key("Return")
    time.sleep(0.5)
    check("Enter activates the focused button", find("Task") is not None)

    # The new-thread composer: Enter inserts a line, Tab leaves, a blocked composer starts nothing.
    check("the blocked composer says why", has_label("Add your Claude token in Settings to start a thread."))
    check("Tab reaches the composer", tab_to("Task") >= 0)
    xinput.text("plan the talk")
    xinput.key("Return")
    xinput.text("second line")
    time.sleep(0.3)
    typed = text_of("Task")
    check("key delivery: typing reaches the composer and Enter inserts a line", typed == "plan the talk\nsecond line", repr(typed))
    xinput.key("Return", modifiers=("Control",))
    time.sleep(0.6)
    check("a blocked composer starts no thread", find("Pause") is None and text_of("Task") == typed)
    xinput.key("Tab")
    time.sleep(0.2)
    after = focused()
    check("Tab leaves the composer", after is not None and after["name"] != "Task" and text_of("Task") == typed, after)
    shot("first-run-blocked")

    # Token entry on Providers, by keyboard.
    check("Tab reaches Open Providers", tab_to("Open Providers") >= 0)
    xinput.key(" ")
    time.sleep(0.8)
    check("Open Providers opens the Providers page", has_label("Providers") and find("Claude token", ("password text", "text", "entry")) is not None)
    check("the card says what is sent", has_label("Running a thread sends its messages, tool results and the files the agent reads to Anthropic."))
    shot("providers-first-run")
    check("Tab reaches the token field", tab_to("Claude token") >= 0)
    xinput.text("sk-test-token-0123")
    time.sleep(0.2)
    shot("providers-token-typed")
    xinput.key("Return")
    saved = wait_for(lambda: has_label("Connected") and find("Replace token") is not None)
    check("Enter in the field saves the token and the card connects", saved)
    check("the field is gone after the save", find("Claude token", ("password text", "text", "entry")) is None)
    shot("providers-connected")
    check("Tab reaches Disconnect", tab_to("Disconnect") >= 0)
    xinput.key(" ")
    check("Disconnect removes the token", wait_for(lambda: has_label("Not connected") and find("Save token") is not None))
    tab_to("Claude token")
    xinput.text("sk-test-token-0123")
    tab_to("Save token")
    xinput.key(" ")
    check("Save token saves", wait_for(lambda: find("Replace token") is not None))

    # Start a thread by keyboard, watch it stream, pause it.
    check("Tab reaches the rail's New thread", tab_to("New thread") >= 0)
    xinput.key(" ")
    time.sleep(0.6)
    check("Tab reaches the composer again", tab_to("Task") >= 0)
    xinput.key("a", modifiers=("Control",))
    xinput.text("write a haiku")
    xinput.key("Return", modifiers=("Control",))
    streaming = wait_for(lambda: find("Pause") is not None, 4)
    check("Ctrl+Enter starts the thread", streaming)
    time.sleep(0.4)
    shot("thread-streaming")
    check("the new thread has a side-panel row", find("write a haiku") is not None)
    record["threadAccessibility"] = [entry for _, entry in nodes() if entry["role"] in INTERACTIVE]
    reached = tab_to("Pause")
    if reached < 0:
        record["threadTabOrder"] = []
        for _ in range(25):
            xinput.key("Tab")
            time.sleep(0.08)
            now = focused()
            record["threadTabOrder"].append([now["role"], now["name"]] if now else None)
    check("Tab reaches Pause", reached >= 0, record.get("threadTabOrder"))
    xinput.key(" ")
    check("Pause stops the stream and marks the message interrupted", wait_for(lambda: has_label("Interrupted") and find("Pause") is None))
    shot("thread-paused")

    # A follow-up: Enter sends, Shift+Enter inserts a line.
    check("Tab reaches the reply composer", tab_to("Message this thread") >= 0)
    xinput.text("one")
    xinput.key("Return", modifiers=("Shift",))
    xinput.text("two")
    time.sleep(0.3)
    check("Shift+Enter inserts a line in a reply", text_of("Message this thread") == "one\ntwo", repr(text_of("Message this thread")))
    shot("reply-two-lines")
    xinput.key("Return")
    sent = wait_for(lambda: find("Pause") is not None, 4)
    check("Enter sends the follow-up", sent and text_of("Message this thread") == "")
    done = wait_for(lambda: find("Pause") is None, 12)
    check("the reply finishes", done)
    shot("thread-done")
    xinput.key("Prior")
    time.sleep(0.4)
    shot("thread-page-up")
    xinput.key("End", modifiers=("Control",))
    time.sleep(0.4)

    check("Tab reaches Events", tab_to("Events") >= 0)
    xinput.key(" ")
    time.sleep(0.6)
    shot("thread-events")
    check("the event log panel lists the thread's events", has_label("state_changed") and has_label("step_started"))

    # Delete, by keyboard: ask, then confirm.
    check("Tab reaches Delete", tab_to("Delete") >= 0)
    xinput.key(" ")
    time.sleep(0.5)
    check("delete asks first", has_label("Delete this thread and everything it stored?") and find("write a haiku") is not None)
    shot("thread-delete-asked")
    check("Tab reaches the confirming button", tab_to("Delete thread") >= 0)
    xinput.key(" ")
    check("confirming deletes the thread and its row", wait_for(lambda: find("write a haiku") is None and find("Task") is not None))

    # The window: drag region, maximise and restore, close.
    ox, oy = origin()
    before = window()
    xinput.drag(ox + 300, oy + 22, ox + 360, oy + 62)
    time.sleep(0.5)
    nx, ny = origin()
    record["drag"] = {"from": [ox, oy], "to": [nx, ny]}
    check("dragging the top bar moves the window", abs((nx - ox) - 60) <= 3 and abs((ny - oy) - 40) <= 3, record["drag"])
    click("Maximise")
    time.sleep(0.8)
    maximised = window()
    click("Maximise")
    time.sleep(0.8)
    restored = window()
    record["maximise"] = {"before": before, "maximised": maximised, "restored": restored}
    check("Maximise fills the screen", int(maximised.get("Width", 0)) > int(before.get("Width", 0)), record["maximise"])
    check("Maximise again restores", restored.get("Width") == before.get("Width"), record["maximise"])
    shot("window-end")
    click("Close")
    closed = wait_for(lambda: APP_PID and not os.path.exists(f"/proc/{APP_PID}"), 12)
    check("Close ends the app", closed)


def scenario_minimise():
    time.sleep(1.0)
    before = window()
    click("Minimise")
    time.sleep(1.0)
    info = sh("xwininfo", "-id", window_id() or "0x0")
    state = re.search(r"Map State:\s+(\S+)", info)
    record["minimise"] = {"mapState": state.group(1) if state else None}
    check("Minimise hides the window", state is not None and state.group(1) != "IsViewable", record["minimise"])
    del before


Atspi.init()
try:
    if SCENARIO == "minimise":
        scenario_minimise()
    else:
        scenario_main()
finally:
    with open(f"{OUT}/drive.json", "w") as handle:
        json.dump(record, handle, indent=1)
failed = [entry for entry in checks if not entry["ok"]]
print(f"{len(checks) - len(failed)} of {len(checks)} checks passed")
sys.exit(1 if failed else 0)
