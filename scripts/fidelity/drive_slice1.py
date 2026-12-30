#!/usr/bin/env python3
"""Drives the slice 1 window with synthetic input and reads it back over AT-SPI, inside the isolated session only.

Run through run-headless.sh, never directly:

  GTK_A11Y=atspi WM=kwin_x11 SCREEN_W=1700 SCREEN_H=1100 \
    AFTER_READY='python3 scripts/fidelity/drive_slice1.py "$OUT" main' \
    scripts/fidelity/run-headless.sh <out-dir> --fidelity-fixture first-run

Scenarios: "main" (accessibility tree, Tab order, composer keys, token entry, start, pause, follow-up,
events, delete, button states, drag, maximise, close) "minimise", "tables" (a reply's tables: the wheel over a wide
one's bar, and the order their cells are read in), "links" (a reply's links: the pointer, the keyboard, the dialog)
"links-minimum" (that dialog at its fullest in the smallest window)
and "links-streaming" (a link's dialog while the reply streams on, on reply-slow); "links-long" and "file-view" (a long
address and a long file read to their end, each line looked for in the pixels). Writes <out-dir>/drive.json and
captures beside it; exits non-zero when a check fails.
"""
import contextlib
import glob
import json
import os
import re
import signal
import sqlite3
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
from reading import Reading  # noqa: E402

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
    """The app's own window: the one titled Saffron (Saffron Dev on a dev build, ADR 0044), or "<thread> — Saffron"
    while a thread is open (item 7), at the design size or larger, not the window manager's frame."""
    best = None
    for line in sh("xwininfo", "-root", "-tree").splitlines():
        found = re.match(r'\s*(0x[0-9a-f]+) "(?:[^"]* \u2014 )?Saffron(?: Dev)?": \(.*?\)\s+(\d+)x(\d+)', line)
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


def sensitive(name):
    """True when the element called name can be used; False when it is disabled or not found."""
    node = find(name, ("text", "entry", "password text"))
    return node is not None and describe(node)["sensitive"]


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
    # DQ-15: on the first run the composer is disabled under the first-run card, whose Open Providers takes its place.
    check("Tab reaches the rail and the first-run card's Open Providers", all(name in order for name in ("New thread", "Settings", "Open Providers")), order)
    check("Tab skips the disabled composer and Start thread", "Task" not in order and "Start thread" not in order, order)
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
    # The press has given it the focus, and GTK shows a focus only for a while after a key: away and back by keys.
    xinput.key("Tab")
    wait_for(lambda: (focused() or {}).get("name") not in (None, "Workflows"))
    xinput.key("Tab", modifiers=("Shift",))
    reached = wait_for(lambda: (focused() or {}).get("name") == "Workflows")
    # The ring is a 2 px outline 2 px outside the 38 px button (delta 2026-12-01, item 1): 21 to 23 px from its centre.
    record["focusRing"] = {"reached": reached, "rest": pixel(f"{OUT}/state-rest.png", x - 22, y)}

    def ring_shows():
        # The app says who has the focus before it has painted it: the ring itself is what tells.
        record["focusRing"]["outsideEdge"] = pixel(shot("state-focus"), x - 22, y)
        return record["focusRing"]["outsideEdge"] != record["focusRing"]["rest"]

    check("keyboard focus draws a ring outside the button", reached and wait_for(ring_shows), record["focusRing"])
    xinput.key(" ")
    time.sleep(0.5)
    check("Space activates the focused button", has_label("Not in this version yet."))
    check("Tab reaches Workspace", tab_to("Workspace") >= 0)
    xinput.key("Return")
    time.sleep(0.5)
    check("Enter activates the focused button", find("Task") is not None)

    # DQ-15 (FirstRun.dc.html): with no token, the first-run card sits over a disabled composer. Typing and Shift+Enter
    # in a composer are checked on the reply below.
    check("the first-run card says what to connect", has_label(BLOCKED), [e["name"] for _, e in nodes() if e["role"] == "label"][:40])
    check("and how", has_label(FIRST_RUN_SENTENCE))
    check("the composer under it takes no input", not sensitive("Task"))
    check("a disabled composer starts no thread", find("Pause") is None)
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
    # The side panel makes its rows anew as the thread's state changes: after the dialog the keyboard is on the thread's row all the same.
    for _ in range(4):
        asked = tab_to("write a haiku") >= 0
        xinput.key("Delete")
        asked = asked and wait_for(lambda: has_label("Delete this thread?"), 4) and find("Pause") is not None
        if asked:
            break
        # The reply had ended before the dialog was there, as on a busy machine: nothing to judge, so another reply.
        xinput.key("Escape")
        wait_for(lambda: find("Pause") is None, 90)
        tab_to("Message this thread")
        xinput.text("again")
        xinput.key("Return")
        wait_for(lambda: find("Pause") is not None, 4)
    done = wait_for(lambda: find("Pause") is None, 90)
    xinput.key("Escape")
    time.sleep(0.6)
    check("after a dialog the keyboard is on its thread's row, though the thread ended meanwhile", asked and done and (focused() or {}).get("name") == "write a haiku", (asked, focused()))
    check("the reply finishes", done)
    shot("thread-done")
    xinput.key("Prior")
    time.sleep(0.4)
    shot("thread-page-up")
    xinput.key("End", modifiers=("Control",))
    time.sleep(0.4)

    toggle_events()
    shot("thread-events")
    check("the Events view lists the thread's events", has_label("state_changed") and has_label("step_started"))

    # Delete, by keyboard (DQ-23): the ⋯ menu's Delete thread…, the dialog, then confirm. The menu opens on Events,
    # Delete thread… is the next row (DQ-89).
    check("Tab reaches More", tab_to("More") >= 0)
    xinput.key(" ")
    time.sleep(0.5)
    check("the menu opens on Events", tab_to("Events", limit=1) >= 0)
    check("the menu's Delete thread… is the next row", tab_to("Delete thread\u2026", limit=2) >= 0)
    xinput.key(" ")
    check("delete asks first", wait_for(lambda: has_label("Delete this thread?"), 4) and find("write a haiku") is not None)
    shot("thread-delete-asked")
    check("Tab reaches the confirming button", tab_to("Delete", limit=4) >= 0)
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


def table_node(starts):
    """A reply's table by the start of its name, shown or not."""
    for node, entry in nodes(showing=False):
        if entry["name"].startswith(starts):
            return node
    return None


def box_of(node):
    box = node.get_extents(Atspi.CoordType.WINDOW)
    return box.x, box.y, box.width, box.height


def labels_under(node):
    return [entry["name"] for child, _ in walk(node) for entry in [describe(child)] if entry["role"] in ("label", "static", "text")]


def scenario_tables():
    """Feature 0041, AC-10 and AC-14, on the reply-tables fixture. A wide table's bar is always there: the wheel must never stop on it."""
    time.sleep(1.0)
    wide = "Table, 12 columns"
    ox, oy = origin()

    def wheel(button, steps):
        for _ in range(steps):
            xinput.button(button, True)
            xinput.button(button, False)
        time.sleep(0.6)

    def place():
        """Where the table is, and where its first column is in it."""
        x, y, width, height = box_of(table_node(wide))
        month = next(node for node, entry in nodes(showing=False) if entry["name"] == "Month 1")
        return x, y, width, height, box_of(month)[0] - x

    def on_bar():
        x, y, width, height, _ = place()
        xinput.move(ox + x + width / 2, oy + y + height - 4)

    xinput.move(ox + 700, oy + 400)
    wheel(4, 150)
    record["tables"] = {}
    said = ("The three tables you asked for.", "Table, 3 columns, 3 rows", wide, "And every one of them:", "Table, 3 columns, 99")
    names = [entry["name"] for _, entry in nodes(showing=False)]
    places = [next((index for index, name in enumerate(names) if name.startswith(start)), -1) for start in said]
    check("the thread's rows are read from the first to the last after coming up from its end", -1 not in places and places == sorted(places), places)
    for end in ("start", "end"):
        if end == "end":
            on_bar()
            xinput.hold("Shift", True)
            wheel(5, 30)
            xinput.hold("Shift", False)
        _, _, _, _, in_table = place()
        for way, button, sign in (("down", 5, -1), ("up", 4, 1)):
            on_bar()
            _, before, _, _, _ = place()
            wheel(button, 2)
            _, after, _, _, still = place()
            record["tables"][f"{end}, {way}"] = [before, after, in_table, still]
            check(f"the wheel {way} over the bar, the table at its {end}, scrolls the thread and not the table",
                  sign * (after - before) > 100 and still == in_table, record["tables"][f"{end}, {way}"])
        shot(f"tables-{end}")
    check("Shift and the wheel over the bar scrolled the table", in_table < -100, in_table)
    on_bar()
    wheel(6, 3)
    check("a wheel that tilts scrolls it back", place()[4] > in_table, place())
    xinput.hold("Shift", True)
    wheel(4, 30)
    xinput.hold("Shift", False)
    x, y, width, height, first = place()
    xinput.drag(ox + x + 60, oy + y + height - 4, ox + x + 160, oy + y + height - 4)
    time.sleep(0.4)
    check("dragging the bar scrolls the table", place()[4] < first - 50, (first, place()[4]))

    read = labels_under(table_node(wide))
    record["tables"]["read"] = read
    check("a table's cells are read from its first row to its last, and nothing else is in it",
          read[:12] == [f"Month {n}" for n in range(1, 13)] and len(read) == 60 and [cell.split(" ")[0] for cell in read[12::12]] == ["1000", "2000", "3000", "4000"], read)

    # The long table, whose rows are given views as they come near: down, and up again.
    xinput.move(ox + 1000, oy + 400)
    for way, button, steps in (("down", 5, 25), ("up", 4, 10)):
        wheel(button, steps)
        numbers = [int(name) for name in labels_under(table_node("Table, 3 columns, 99")) if name.isdigit()]
        record["tables"][f"numbers {way}"] = numbers
        check(f"the rows of a long table are read in order after scrolling {way}", len(numbers) > 10 and numbers == sorted(numbers), numbers)

    # Tab to it from above shows its start, not its end.
    wheel(4, 60)
    label = next(node for node, entry in nodes(showing=False) if entry["name"] == "And every one of them:")
    for _ in range(12):
        if box_of(label)[1] < 700:
            break
        wheel(5, 1)
    x, y, width, height = box_of(label)
    xinput.click(ox + x + 40, oy + y + height / 2)
    xinput.key("Tab")
    time.sleep(0.6)
    top = box_of(table_node("Table, 3 columns, 99"))[1]
    record["tables"]["tab"] = [(focused() or {}).get("name"), top]
    check("Tab to a table higher than the thread shows its start", (focused() or {}).get("name", "").startswith("Table, 3 columns, 99") and 90 <= top < 200, record["tables"]["tab"])


def link_nodes(showing=True):
    return [(node, entry) for node, entry in nodes(showing) if entry["role"] == "link"]


def opened_links():
    """What the fixtures' stand-in for the browser was asked to open: no fixture ever opens a page."""
    found = [os.path.join(folder, "opened-links") for folder, _, files in os.walk(OUT) if "opened-links" in files]
    return open(found[0]).read().split("\n")[:-1] if found else []


def scenario_links():
    """Feature 0041, AC-11 to AC-14, on the reply-links fixture."""
    time.sleep(1.0)
    ox, oy = origin()
    dialog = "Open this link?"
    guide = "https://docs.example.com/guide?q=caf%C3%A9#start"
    trap = '<a href="https://trap.example/">this & that</a>'

    def wheel(button, steps):
        xinput.move(ox + 700, oy + 600)
        for _ in range(steps):
            xinput.button(button, True)
            xinput.button(button, False)
        time.sleep(0.8)

    def is_open():
        return has_label(dialog)

    def press(name, at=None):
        node = find(name, ("link",))
        x, y, width, height = box_of(node)
        xinput.click(ox + x + (width / 2 if at is None else at), oy + y + height / 2)
        time.sleep(0.6)

    def close():
        xinput.key("Escape")
        time.sleep(0.4)

    at_end = [entry["name"] for _, entry in link_nodes(showing=False)]
    check("only links near what is shown are in the tree", 0 < len(at_end) < 40 and all(name.startswith("page ") for name in at_end), at_end)
    wheel(4, 150)
    at_top = [entry["name"] for _, entry in link_nodes(showing=False)]
    record["links"] = {"end": at_end, "top": at_top}
    check("a row that is used again has only its own links", at_top[:1] == ["the guide"] and at_top[2:3] == ["the notes"]
          and "page 60" not in at_top and len(set(at_top)) == len(at_top), at_top)
    shot("links")

    # The pointer.
    press("the guide")
    shot("links-dialog")
    check("a press on a link shows the dialog", is_open() and has_label("docs.example.com") and has_label(guide), focused())
    check("Cancel has the focus", (focused() or {}).get("name") == "Cancel", focused())
    told = find("Cancel").get_description()
    check("and tells a screen reader the site, not the address", told == "Site: docs.example.com.", told)
    check("and nothing is opened", opened_links() == [], opened_links())
    close()
    shot("links-closed")
    check("Escape closes it and opens nothing", not is_open() and opened_links() == [], opened_links())
    check("the words beside a link are no link", not (press("the guide", -20) or is_open()))

    # AC-13b: a quick second press, on where Open in browser is about to be.
    press("the guide")
    open_button = centre(find("Open in browser"))
    close()
    x, y, width, height = box_of(find("the guide", ("link",)))
    xinput.move(ox + x + width / 2, oy + y + height / 2)
    xinput.button(1, True)
    xinput.button(1, False)
    xinput.move(*open_button, 0)
    xinput.button(1, True)
    xinput.button(1, False)
    time.sleep(0.6)
    check("a press that comes with the dialog opens nothing", is_open() and opened_links() == [], opened_links())
    # The press itself had given the button the keyboard: Enter and Space would then open the link.
    check("and leaves the keyboard on Cancel", (focused() or {}).get("name") == "Cancel", focused())
    time.sleep(0.5)
    xinput.key("Return")
    time.sleep(0.6)
    check("so a later Enter cancels", not is_open() and opened_links() == [], opened_links())

    # The same press held until the dialog could be read is still the one that was made before.
    xinput.move(ox + x + width / 2, oy + y + height / 2)
    xinput.button(1, True)
    xinput.button(1, False)
    xinput.move(*open_button, 0)
    xinput.button(1, True)
    time.sleep(1.2)
    xinput.button(1, False)
    time.sleep(0.4)
    check("a press that comes with the dialog and is held opens nothing", is_open() and opened_links() == [], opened_links())
    check("and leaves the keyboard on Cancel too", (focused() or {}).get("name") == "Cancel", focused())
    close()

    # Let go somewhere else it is no click at all, but the button had the keyboard: Space goes to the one GTK says has it.
    xinput.move(ox + x + width / 2, oy + y + height / 2)
    xinput.button(1, True)
    xinput.button(1, False)
    xinput.move(*open_button, 0)
    xinput.button(1, True)
    xinput.move(open_button[0], open_button[1] + 120)
    xinput.button(1, False)
    time.sleep(1.2)
    check("a press that is let go off the button leaves the keyboard on Cancel", is_open() and (focused() or {}).get("name") == "Cancel", focused())
    xinput.key("space")
    time.sleep(0.8)
    check("so Space opens nothing", opened_links() == [], opened_links())
    if is_open():
        close()

    # A press is as old as the display says, not as the window's getting to it: the window stands still just after the dialog was drawn, and has all three
    # keys to handle once the dialog has long been there.
    for by in ("Enter", "the pointer"):
        xinput.click(ox + x + width / 2, oy + y + height / 2, pause=0.1)
        os.kill(APP_PID, signal.SIGSTOP)
        if by == "Enter":
            xinput.key("Tab", pause=0)
            xinput.key("Tab", pause=0)
            xinput.key("Return", pause=0)
        else:
            xinput.click(*open_button, pause=0)
        time.sleep(0.8)
        os.kill(APP_PID, signal.SIGCONT)
        time.sleep(0.8)
        check(f"a press by {by} made too early opens nothing when it is handled late", is_open() and opened_links() == [], opened_links())
        if is_open():
            close()

    # A key that is pressed before the dialog could be read, and held: the display repeats it by itself, long after that.
    for held in ("Return", "space"):
        for _ in range(3):
            xinput.click(ox + x + width / 2, oy + y + height / 2)
            xinput.key("Tab", pause=0)
            xinput.key("Tab", pause=0)
            xinput.hold(held, True)
            time.sleep(2)
            on = (focused() or {}).get("name")
            xinput.hold(held, False)
            time.sleep(0.4)
            if on == "Open in browser" or opened_links():
                break
            if is_open():
                close()
        check(f"a held {held} on Open in browser opens nothing", on == "Open in browser" and is_open() and opened_links() == [], (on, opened_links()))
        close()

    press("the guide")
    time.sleep(0.5)
    xinput.click(*open_button)
    time.sleep(0.6)
    check("Open in browser opens the address that was shown, once", not is_open() and opened_links() == [guide], opened_links())

    # AC-14: a link in a table's cell, by the pointer. The keyboard goes on from the cell, however the dialog closes.
    for answer in ("Escape", "Copy address", "Open in browser"):
        press("first 1")
        time.sleep(0.5)
        if answer == "Escape":
            close()
        else:
            click(answer)
            time.sleep(0.6)
        back_on = (focused() or {}).get("name", "")
        xinput.key("Tab")
        time.sleep(0.3)
        check(f"a cell has the keyboard again after its link's dialog: {answer}", not is_open() and back_on.startswith("Row 1: first 1") and (focused() or {}).get("name") == "first 1", (back_on, focused()))
    check("and only Open in browser opened it", opened_links() == [guide, "https://example.com/first/1"], opened_links())

    # A drag over a link selects; it is no press.
    x, y, width, height = box_of(find("the notes", ("link",)))
    xinput.drag(ox + x + 5, oy + y + height / 2, ox + x + width - 5, oy + y + height / 2)
    time.sleep(0.4)
    check("text is selected across a link without a press", not is_open())
    shot("links-selected")

    # AC-13a: text that looks like markup, by press and by context menu.
    line = next(node for node, entry in nodes() if entry["name"].startswith('<a href="https://trap.example/">press me'))
    x, y, width, height = box_of(line)
    xinput.click(ox + x + 200, oy + y + height / 2)
    time.sleep(0.4)
    check("text that looks like a link is text", not is_open() and len(opened_links()) == 2, opened_links())
    # The message box has GTK's menu, which shows that this press would open one; a label in the app has none.
    for name, target in (("the message box", find("Message this thread")), ("text that looks like one", line), ("a link", find(trap, ("link",)))):
        x, y, width, height = box_of(target)
        xinput.move(ox + x + 60, oy + y + height / 2)
        xinput.button(3, True)
        xinput.button(3, False)
        time.sleep(0.6)
        menu = [entry["name"] for _, entry in nodes(showing=False) if entry["role"] == "menu"]
        record["links"][f"menu on {name}"] = menu
        check(f"a context menu on {name}: {'one' if name == 'the message box' else 'none, and no dialog'}", len(menu) == (1 if name == "the message box" else 0) and not is_open(), menu)
        close()
    press(trap)
    check("a link named like markup says its name as text and opens only its own address", is_open() and has_label("https://real.example/") and has_label(trap))
    close()

    # AC-14: by the keyboard, from the composer back up and down again.
    order = ["the guide", at_top[1], "the notes", "Not encrypted", "the dev server", "another script", "www.bank.example", "all of it at once", trap,
             "first 1", "second 1", "third 1", "first 2", "second 2", "first 60", "second 60", "third 60", "page 1", "page 2"]
    press("the guide")
    close()

    def stops(last, modifiers=()):
        """The links Tab comes to, up to one of them; text and tables are stops too."""
        found = []
        for _ in range(60):
            xinput.key("Tab", modifiers)
            time.sleep(0.3)
            now = focused() or {}
            if now.get("role") == "link":
                found.append(now["name"])
                if now["name"] in ("the guide", "first 1"):
                    shot("links-focus-" + now["name"].replace(" ", "-"))
            if now.get("name") == last:
                break
        return found

    reached = stops(order[-1])
    record["links"]["tab"] = reached
    check("Tab goes from link to link in the order they are read, through a table and to its rows that aren't near", reached == order, reached)
    back = stops("the guide", ("Shift",))
    record["links"]["back"] = back
    check("and Shift+Tab goes back through all of them", back == order[-2::-1], back)
    reached = stops("third 60")
    shot("links-focus-far")
    xinput.key("Return")
    time.sleep(0.6)
    check("Enter shows the dialog", is_open() and has_label("https://example.com/third/60"))
    close()
    check("the focus is on the link again", (focused() or {}).get("name") == "third 60", focused())

    wheel(4, 150)
    press("all of it at once")
    close()
    press("the guide")
    x, y, width, height = box_of(next(node for node, entry in nodes() if entry["name"] == guide))
    check("a short address has room for itself in a dialog that comes after others", height >= 14 and box_of(find("Cancel"))[1] > y + height + 60, (y, height))
    close()
    with open(f"{OUT}/app.log", errors="replace") as handle:
        log = handle.read()
    logs = [os.path.join(folder, name) for folder, _, files in os.walk(OUT) for name in files if name.endswith((".log", ".json", ".clef")) and name != "drive.json"]
    log += "".join(open(path, errors="replace").read() for path in logs)
    check("no address is in a log", "/guide?q" not in log and "real.example" not in log and "third/60" not in log)


def scenario_links_streaming():
    """AC-14 on the reply-slow fixture: while a link's dialog is open the reply streams on, and the view the link was in is used for other rows."""
    ox, oy = origin()
    box = "Message this thread"

    def name():
        return (focused() or {}).get("name")

    def reach():
        for _ in range(12):
            xinput.click(*centre(find(box)))
            for _ in range(5):
                xinput.key("Tab", ("Shift",))
                time.sleep(0.05)
                if (focused() or {}).get("role") == "link":
                    return True
        return False

    def again():
        # To the end first: Shift+Tab can have gone to a link above the view, and a thread the user scrolled up in stays where it is.
        xinput.move(ox + 900, oy + 400)
        for _ in range(200):
            xinput.button(5, True)
            xinput.button(5, False)
        time.sleep(0.4)
        xinput.click(*centre(find(box)))
        xinput.text("again")
        xinput.key("Return")

    for by in ("Enter", "a press"):
        tries = []
        for _ in range(6):
            wait_for(lambda: len(link_nodes()) > 5, 10)
            reached = reach()
            link = name()
            if by == "a press":
                node = find(link, ("link",))
                if node is None:
                    # The reply streamed on and took it out of view meanwhile: nothing to press, so nothing to judge.
                    tries.append([link, False, False])
                    gone = False
                    wait_for(lambda: find("Pause") is None, 120)
                    again()
                    continue
                x, y, width, height = box_of(node)
                xinput.click(ox + x + width / 2, oy + y + height / 2)
            else:
                xinput.key("Return")
            opened = wait_for(lambda: has_label("Open this link?"), 2)
            # Shift+Tab to a link above the view scrolls up to it, as it should, and the thread then follows its end no more: that link stays where it is,
            # as does one of a reply that had ended. There is nothing to judge: another try.
            gone = reached and opened and wait_for(lambda: find(link, ("link",)) is None or find("Pause") is None, 120) and find(link, ("link",)) is None
            tries.append([link, opened, gone])
            if gone:
                break
            if opened:
                xinput.key("Escape")
                time.sleep(0.4)
            wait_for(lambda: find("Pause") is None, 120)
            again()
        check(f"by {by}: a link's row goes far while its dialog is open", gone, tries)
        before = [entry["name"] for _, entry in link_nodes()]
        xinput.key("Escape")
        time.sleep(0.6)
        after = [entry["name"] for _, entry in link_nodes()]
        check(f"by {by}: the message box has the keyboard, not another link", name() == box, focused())
        check(f"by {by}: and the thread stays at its end", int(after[-1].split(".")[0].split()[-1]) >= int(before[-1].split(".")[0].split()[-1]), (before[-1:], after[-1:]))
        wait_for(lambda: find("Pause") is None, 120)
        again()
        time.sleep(1.0)


def scenario_links_minimum():
    """AC-11 in the smallest window, 960x640: with everything there is to say at once, and the longest address, the host and the buttons are in view."""
    time.sleep(1.0)
    xinput.move(600, 350)
    for _ in range(150):
        xinput.button(4, True)
        xinput.button(4, False)
    time.sleep(0.8)
    xinput.click(*centre(find("all of it at once", ("link",))))
    time.sleep(0.8)
    shot("links-dialog-worst")
    host = next((node for node, entry in nodes() if entry["name"].startswith("xn--")), None)
    boxes = [box_of(node) for node in (host, *(find(name) for name in ("Cancel", "Copy address", "Open in browser"))) if node is not None]
    record["links-minimum"] = boxes
    check("the host and the buttons are in view", len(boxes) == 4 and all(y >= 0 and y + height <= 640 for _, y, _, height in boxes), boxes)
    check("and the address says how long it is", has_label("2,048 characters"))

    # AC-11: all of it can be read by the keyboard.
    address = next(node for node, entry in nodes() if entry["name"].startswith("http://xn--"))

    def top_after(key):
        if key:
            xinput.key(key)
            time.sleep(0.4)
        return box_of(address)[1]

    start = top_after(None)
    end = top_after("End")
    up = top_after("Prior")
    home = top_after("Home")
    page = top_after("Next")
    line = top_after("Down")
    record["links-minimum-scroll"] = [start, end, up, home, page, line]
    check("the keys scroll it: End, Page Up, Home, Page Down and Down", end < start and end < up <= home == start and page < home and page - 40 < line < page, record["links-minimum-scroll"])


def scenario_links_long():
    """AC-11: an address longer than its area, read to its end with Page Down and back with the wheel: every part of it is drawn whole, in the pixels."""
    time.sleep(1.0)
    ox, oy = origin()
    xinput.move(ox + 600, oy + 350)
    for _ in range(150):
        xinput.button(4, True)
        xinput.button(4, False)
    time.sleep(0.8)
    xinput.click(*centre(find("all of it at once", ("link",))))
    time.sleep(0.8)
    xinput.move(ox + 5, oy + 5)
    address = next(node for node, entry in nodes() if entry["name"].startswith("http://xn--"))
    pane = address
    while pane.get_role_name() != "scroll pane":
        pane = pane.get_parent()
    left, top, width, height = box_of(pane)
    total = box_of(address)[3]
    # Geist Mono at 12 is 17.4 high (30 lines are 523).
    lines = round(total / 17.44)
    record["links-long"] = {"pane": [left, top, width, height], "address": total, "lines": lines}
    check("the address is longer than its area", total > height + 40, record["links-long"])
    reading = Reading(alike=False)

    def look(name):
        time.sleep(0.6)
        start = box_of(address)[1]
        reading.look((ox + left + 2, oy + top, ox + left + width - 14, oy + top + height),
                     {line: (oy + start + round(line * total / lines), oy + start + round((line + 1) * total / lines)) for line in range(lines)})
        shot(f"links-long-{name}")
        return start

    def read(way, step):
        at = look(f"{way}-0")
        for turn in range(1, 60):
            step()
            now = look(f"{way}-{turn}")
            if now == at:
                return
            at = now

    read("keys", lambda: xinput.key("Next"))
    check("Page Down goes to its end", box_of(address)[1] + total <= top + height, (box_of(address), top, height))
    check("and every line of it was drawn whole", reading.unseen == [], reading.unseen)
    xinput.key("Home")
    time.sleep(0.6)
    xinput.move(ox + left + width / 2, oy + top + height / 2)
    read("wheel", lambda: (xinput.button(5, True), xinput.button(5, False)))
    check("the wheel goes to its end too", box_of(address)[1] + total <= top + height, (box_of(address), top, height))
    record["links-long"]["inks"] = reading.inks
    check("nothing is ever painted over a line inside the area", reading.painted_over == [], reading.painted_over)


def scenario_file_view():
    """The file view reads the same way (DQ-193): each line of a file longer than the dialog is drawn whole on the way to its end."""
    check("the file is open", wait_for(lambda: has_label("Read-only")))
    ox, oy = origin()
    xinput.move(ox + 5, oy + 5)
    wanted = [f"{number}. Contract test {number - 3}: " for number in range(24, 44)]
    reading = Reading(alike=False)
    pane = next(node for node, entry in nodes() if entry["name"].startswith(wanted[0]))
    while pane.get_role_name() != "scroll pane":
        pane = pane.get_parent()
    left, top, width, height = box_of(pane)
    record["file-view"] = {"pane": [left, top, width, height]}

    def look(name):
        time.sleep(0.6)
        shown = {}
        for node, entry in nodes():
            if entry["role"] == "label" and re.match(r"\d+\. ", entry["name"]):
                _, y, _, high = box_of(node)
                shown[int(entry["name"].split(".")[0])] = (oy + y, oy + y + high)
        reading.look((ox + left + 2, oy + top, ox + left + width - 14, oy + top + height), shown)
        shot(f"file-view-{name}")
        return shown

    for key in ("Next", "Down"):
        at = look(f"{key}-0")
        for turn in range(1, 60):
            xinput.key(key)
            now = look(f"{key}-{turn}")
            if now == at:
                break
            at = now
        record["file-view"][key] = reading.inks
        check(f"{key} goes to the file's end", 43 in reading.inks, sorted(reading.inks))
        check(f"every numbered line of it was drawn whole on the way with {key}", reading.unseen == [], reading.unseen)
        xinput.key("Home")
    check("nothing is ever painted over a line inside the view", reading.painted_over == [], reading.painted_over)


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


TOKEN = "sk-test-token-0123"
# DQ-15: the first-run card's title and sentence; the words "Claude" and "Claude Code" come from the adapter.
BLOCKED = "Connect Claude to start"
FIRST_RUN_SENTENCE = "Saffron runs Claude Code with your Claude token. Add it on Providers."
KEPT = os.path.join(os.environ.get("XDG_DATA_HOME", OUT), "drive-kept-reply")
INTERRUPTED_ROW = "The run was interrupted. Send a message to continue."
CANARY = "write the plan canary7391"


def press(name):
    """Moves keyboard focus to the element called name with Tab and activates it with Space."""
    reached = tab_to(name)
    if reached >= 0:
        xinput.key(" ")
        time.sleep(0.5)
    return reached >= 0


def toggle_events():
    """Opens or closes the right panel on its Events view with Ctrl+Shift+E: Events is not a header button (DQ-80)."""
    xinput.key("e", modifiers=("Control", "Shift"))
    time.sleep(0.5)
    return True


def save_token():
    """Opens Providers from wherever it is offered and saves the dummy token, by keyboard."""
    if find("Open Providers") is not None:
        press("Open Providers")
    else:
        press("Settings")
    if find("Replace token") is not None:
        press("Replace token")
    ok = tab_to("Claude token") >= 0
    xinput.text(TOKEN)
    xinput.key("Return")
    return ok and wait_for(lambda: has_label("Connected") and find("Replace token") is not None)


def new_thread(text):
    """Starts a Scratchpad thread with text, by keyboard. Returns False if the composer could not be reached."""
    if not press("New thread"):
        return False
    if tab_to("Task") < 0:
        return False
    xinput.key("a", modifiers=("Control",))
    xinput.text(text)
    xinput.key("Return", modifiers=("Control",))
    return True


def open_thread(title):
    return click(title) and wait_for(lambda: any(e["name"] == title for _, e in nodes() if e["role"] == "label"), 4)


def close_app():
    click("Close")
    return wait_for(lambda: APP_PID and not os.path.exists(f"/proc/{APP_PID}"), 15)


def signal_app(signal_number):
    os.kill(APP_PID, signal_number)
    return wait_for(lambda: not os.path.exists(f"/proc/{APP_PID}"), 15)


# The long reply opens with this heading and repeats it. A reply is drawn as Markdown (feature 0041), so once its line has
# ended the heading is one to a reader too, not a label.
HEADING = "Provider interface"


def streams():
    """The reply is on the screen, drawn as what it is, while the turn runs on."""
    return find("Pause") is not None and find(HEADING, ("heading",)) is not None


def in_store(title):
    """The agent's last text in the thread as the store has it, also while it is streaming, and whether it was interrupted."""
    stores = glob.glob(os.path.join(os.environ["XDG_DATA_HOME"], "saffron-fixtures", "*", "saffron.db"))
    with contextlib.closing(sqlite3.connect(f"file:{stores[0]}?mode=ro", uri=True, timeout=5)) as store:
        going = store.execute("select text from message_in_flight join thread on id = thread_id where title = ?", (title,)).fetchone()
        rows = store.execute("select payload_json from event join thread on id = thread_id where title = ? and kind = 'message' order by seq", (title,)).fetchall()
    if going is not None:
        return going[0], False
    said = [message for message in (json.loads(row[0]) for row in rows) if message["role"] == "agent"]
    # Of the paused thread's two replies the first is the long one.
    said = next((message for message in said if message.get("interrupted")), said[-1] if said else {"text": ""})
    return said["text"], bool(said.get("interrupted"))


def bare(text):
    """Letters and digits only: the marks of Markdown aren't on the screen, and a line is broken elsewhere there."""
    return "".join(filter(str.isalnum, text))


def shows_end_of(text):
    """The last three lines of the text are on the screen, and one of the screen's texts ends where it ends."""
    lines = [line for line in map(bare, text.splitlines()) if line][-3:]
    shown = [bare(entry["name"]) for _, entry in nodes() if entry["role"] in ("label", "static", "text", "heading")]
    return len(lines) == 3 and all(any(line in name for name in shown) for line in lines) and any(name.endswith(lines[-1]) for name in shown)


def remember(title):
    """What the store has of the thread's reply now, for the next launch to compare with: a file of this check's in the run's data folder."""
    text, _ = in_store(title)
    with open(KEPT, "w", encoding="utf-8") as file:
        file.write(text)
    return text


def kept(title):
    """The interrupted reply is in the store, no shorter than it was before the quit, and its end is on the screen."""
    with open(KEPT, encoding="utf-8") as file:
        before = file.read()
    text, interrupted = in_store(title)
    ok = interrupted and len(before) > 0 and text.startswith(before) and wait_for(lambda: find(HEADING, ("heading",)) is not None and shows_end_of(text), 5)
    record.setdefault("kept", {})[title] = {"before": len(before), "after": len(text), "interrupted": interrupted, "ok": bool(ok)}
    return ok


def scenario_engine_a():
    """Real engine, first launch: no token, save one, start, stream, pause, follow up, events, the failure rows, quit."""
    time.sleep(1.0)
    check("first run: the first-run card asks for a token", has_label(BLOCKED))
    check("first run: the footer says not connected", has_label("Not connected"))
    check("first run: the composer under the card takes no input", not sensitive("Task"))
    check("first run: nothing starts without a token", find("Pause") is None)
    shot("a1-first-run")
    check("a token can be saved", save_token())
    shot("a2-connected")

    check("a thread can be started", new_thread(CANARY))
    check("the reply streams", wait_for(lambda: find("Pause") is not None, 5))
    check("the new thread is in the side panel", find(CANARY) is not None)
    check("text arrives while the turn is still running", wait_for(streams, 5))
    shot("a3-streaming")
    check("Pause is pressed", click("Pause"))
    check("the paused message is marked interrupted", wait_for(lambda: has_label("Interrupted") and find("Pause") is None, 10))
    remember(CANARY)
    check("the partial text is kept", kept(CANARY))
    shot("a4-paused")

    check("the reply composer is reachable", tab_to("Message this thread") >= 0)
    xinput.text("short reply please")
    xinput.key("Return")
    check("a follow-up gets its reply in the same thread", wait_for(lambda: has_label("Done.") and find("Pause") is None, 10))
    check("the composer is empty after sending", text_of("Message this thread") == "")
    shot("a5-follow-up")
    check("Events opens from its chord", toggle_events())
    for kind in ("message", "state_changed", "step_started", "usage", "step_finished"):
        check(f"the event log lists {kind}", has_label(kind))
    shot("a6-events")
    toggle_events()

    check("a thread whose token is refused can be started", new_thread("please reject this"))
    check("a refused token is an error row", wait_for(lambda: has_label("Anthropic didn't accept your Claude token."), 8))
    shot("a7-rejected")
    press("Settings")
    check("the card says the token was rejected", wait_for(lambda: has_label("Token rejected"), 4))
    shot("a8-rejected-card")
    check("replacing the token reconnects", save_token())

    check("a thread that hits the limit can be started", new_thread("hit the limit"))
    check("the usage limit row carries a reset time", wait_for(lambda: has_label_starting("You've reached your plan's usage limit. It resets at "), 8))
    shot("a9-usage-limit")

    check("a thread whose stream breaks can be started", new_thread("broken stream"))
    check("a provider error part-way is an error row", wait_for(lambda: has_label("The run stopped because of a provider error. Send a message to try again."), 10))
    check("the text that had arrived is kept", has_label_starting("Both findings stand."))
    shot("a10-provider-error")

    check("a thread whose final text differs can be started", new_thread("differ at the end"))
    check("the final text replaces what streamed", wait_for(lambda: has_label("Final text that differs.") and find("Pause") is None, 10))
    check("the streamed draft is gone", not has_label_starting("Both findings stand."))
    shot("a11-final-text")
    check("Close ends the app", close_app())


def scenario_engine_b():
    """Second launch on the same data: everything is back. Then SIGTERM in the middle of a reply."""
    time.sleep(1.0)
    for title in (CANARY, "please reject this", "hit the limit", "broken stream", "differ at the end"):
        check(f"restored row: {title}", find(title) is not None)
    # Whichever thread was open, Saffron opens on All threads (ADR 0077).
    check("it opens on All threads", has_label("All threads") or find("All threads", ("heading",)) is not None)
    shot("b1-relaunched")
    check("the thread that was open last has its text", open_thread("differ at the end") and wait_for(lambda: has_label("Final text that differs."), 5))
    check("the first thread opens", open_thread(CANARY))
    check("its interrupted reply is back", wait_for(lambda: has_label("Interrupted"), 5) and kept(CANARY))
    check("its follow-up and reply are back", has_label("short reply please") and has_label("Done."))
    toggle_events()
    check("its event log is back", wait_for(lambda: has_label("usage") and has_label("step_finished"), 5))
    shot("b2-restored-thread")
    toggle_events()
    check("the broken thread still shows its error", open_thread("broken stream") and wait_for(lambda: has_label("The run stopped because of a provider error. Send a message to try again."), 5))
    # The in-memory secret store of this check forgets its token between launches; the real keychain does not.
    record["tokenAfterRelaunch"] = "missing" if has_label("Not connected") else "present"
    check("a token can be saved again", save_token())
    check("a long thread can be started", new_thread("long one before sigterm"))
    check("it streams", wait_for(streams, 6))
    wait_for(lambda: in_store("long one before sigterm")[0] != "", 5)
    remember("long one before sigterm")
    check("SIGTERM ends the app", signal_app(15))


def scenario_engine_c():
    """Third launch: the thread SIGTERM caught is paused, not failed. Then SIGKILL in the middle of a reply."""
    time.sleep(1.0)
    check("the thread SIGTERM caught is shown", open_thread("long one before sigterm") and kept("long one before sigterm"))
    check("a clean quit pauses: the reply is marked interrupted", has_label("Interrupted"))
    check("a clean quit pauses: there is no error row", not has_label(INTERRUPTED_ROW))
    check("no thread is still working", find("Pause") is None)
    shot("c1-after-sigterm")
    check("a token can be saved again", save_token())
    check("another long thread can be started", new_thread("long two before sigkill"))
    check("it streams", wait_for(streams, 6))
    wait_for(lambda: in_store("long two before sigkill")[0] != "", 5)
    remember("long two before sigkill")
    check("SIGKILL ends the app", signal_app(9))


def scenario_engine_d():
    """Fourth launch: the thread SIGKILL caught failed and can be retried. Then delete a thread."""
    time.sleep(1.0)
    check("the thread SIGKILL caught is shown with its partial text", open_thread("long two before sigkill") and kept("long two before sigkill"))
    check("a crash fails: the error row says it was interrupted", has_label(INTERRUPTED_ROW))
    check("no thread is still working", find("Pause") is None)
    shot("d1-after-sigkill")
    check("the first thread opens", open_thread(CANARY))
    check("More is reachable", press("More"))
    check("its Delete thread… is reachable", press("Delete thread\u2026"))
    check("delete asks first", wait_for(lambda: has_label("Delete this thread?"), 4) and find(CANARY) is not None)
    check("the confirming button is reachable", press("Delete"))
    check("the thread is gone from the side panel", wait_for(lambda: find(CANARY) is None, 6))
    check("the other threads are still there", find("broken stream") is not None)
    shot("d2-deleted")
    check("Close ends the app", close_app())


def scenario_engine_runtime():
    """The provider's program is not installed: said on the card, and the composer is blocked once a token is stored."""
    time.sleep(1.0)
    check("with no token the token comes first", has_label(BLOCKED))
    press("Open Providers")
    check("the card's program row says not found", wait_for(lambda: has_label("Not found") and has_label("Looked in your PATH"), 4))
    tab_to("Claude token")
    xinput.text(TOKEN)
    xinput.key("Return")
    check("with a token the card says the program is missing", wait_for(lambda: has_label("Claude Code not found"), 5))
    shot("runtime-missing-card")
    press("Workspace")
    check("the composer is blocked by the missing program", wait_for(lambda: has_label("Claude Code isn't installed, or isn't on your PATH."), 4))
    tab_to("Task")
    xinput.text("cannot start")
    xinput.key("Return", modifiers=("Control",))
    time.sleep(0.6)
    check("nothing starts", find("Pause") is None and find("cannot start") is None)
    shot("runtime-missing-composer")
    check("Close ends the app", close_app())


def scenario_real_first():
    """The real composition on an empty throwaway keyring: first run, then a dummy token saved. No thread is started."""
    time.sleep(1.5)
    record["labels"] = sorted({e["name"] for _, e in nodes() if e["role"] == "label" and e["name"]})
    check("first run shows on the real composition", has_label(BLOCKED) and has_label("Not connected"))
    shot("real-first-run")
    press("Open Providers")
    check("the card names the provider, its token and its program", wait_for(lambda: has_label("Anthropic") and has_label("Claude token") and has_label("Claude Code"), 5))
    record["providerLabels"] = sorted({e["name"] for _, e in nodes() if e["role"] == "label" and e["name"]})
    shot("real-providers")
    check("the token field is reachable", tab_to("Claude token") >= 0)
    xinput.text("not a real token")
    xinput.key("Return")
    check("a malformed token is refused with a line under the field", wait_for(lambda: has_label_starting("That doesn't look like"), 5))
    shot("real-malformed")
    check("Close ends the app", close_app())


def frames():
    """How many top-level windows the app has."""
    target = app()
    return target.get_child_count() if target is not None else 0


def scenario_twice():
    """After a second launch and an activation from outside (both made by check-engine.sh before this runs)."""
    time.sleep(2.0)
    with open(f"{OUT}/second.exit") as handle:
        code = handle.read().strip()
    with open(f"{OUT}/second.log") as handle:
        said = handle.read().strip()
    record["secondLaunch"] = {"exit": code, "said": said[-200:]}
    check("the second launch exits 0", code == "0", record["secondLaunch"])
    check("the second launch says the app is already running", "already running" in said, record["secondLaunch"])
    check("one window after the second launch and an activation from outside", frames() == 1, frames())
    check("the window still works", find("Task") is not None and has_label(BLOCKED))
    shot("twice-one-window")
    check("Close ends the app", close_app())


SCENARIOS = {
    "twice": scenario_twice,
    "main": scenario_main, "minimise": scenario_minimise, "tables": scenario_tables, "links": scenario_links, "links-minimum": scenario_links_minimum, "links-streaming": scenario_links_streaming, "links-long": scenario_links_long, "file-view": scenario_file_view,
    "engine-a": scenario_engine_a, "engine-b": scenario_engine_b, "engine-c": scenario_engine_c, "engine-d": scenario_engine_d,
    "engine-runtime": scenario_engine_runtime, "real-first": scenario_real_first,
}

Atspi.init()
try:
    SCENARIOS[SCENARIO]()
finally:
    with open(f"{OUT}/drive.json", "w") as handle:
        json.dump(record, handle, indent=1)
failed = [entry for entry in checks if not entry["ok"]]
print(f"{len(checks) - len(failed)} of {len(checks)} checks passed")
sys.exit(1 if failed else 0)
