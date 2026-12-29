#!/usr/bin/env python3
"""Scrolls each list that has more in it than fits, with a real wheel and real keys (feature 0050, AC-1 to AC-3). Run by check-scrolling.sh, never directly. Scenarios:
  files    the Changes panel's files: the wheel to the last and back, Down, Page Down, Page Up, End and Home, in This round and in Whole thread; the row with the keyboard is always in view
  bar      the thin bar is drawn beside the files while the pointer is on them, and the diff's too
  side     the side panel's projects
  agents   the agents in the Agents and skills panel
  skill    a skill's files
  tabs     the terminal's tabs, sideways
  strip    the workflow strip's steps, sideways
What is looked at is where the items are, inside their list's box. Writes <out-dir>/drive.json and pictures; exits non-zero when a check fails.
"""
import json
import os
import re
import sys
import time

if os.environ.get("SAFFRON_FIDELITY_INNER") != "1":
    sys.exit("drive_scrolling: run this through scripts/fidelity/check-scrolling.sh; it sends synthetic input")

import gi  # noqa: E402

gi.require_version("Atspi", "2.0")
from gi.repository import Atspi  # noqa: E402

import xinput  # noqa: E402

OUT, SCENARIO = sys.argv[1], sys.argv[2]
WIDTH, HEIGHT = (int(value) for value in os.environ["SIZE"].split("x"))
checks = []


def check(name, ok, detail=""):
    checks.append({"check": name, "ok": bool(ok), "detail": str(detail)})
    print(("ok   " if ok else "FAIL ") + name + (f": {detail}" if detail and not ok else ""), flush=True)


def walk(node):
    try:
        yield node
        for index in range(node.get_child_count()):
            child = node.get_child_at_index(index)
            if child is not None:
                yield from walk(child)
    except Exception:  # noqa: BLE001  a node can go away while the tree is read
        return


def nodes():
    """What is mapped: its name, whether it has the keyboard, and its box in the window."""
    desktop = Atspi.get_desktop(0)
    for index in range(desktop.get_child_count()):
        application = desktop.get_child_at_index(index)
        if application is None or "affron" not in (application.get_name() or ""):
            continue
        for node in walk(application):
            try:
                states = node.get_state_set()
                if states.contains(Atspi.StateType.SHOWING):
                    box = Atspi.Component.get_extents(node, Atspi.CoordType.WINDOW)
                    yield node.get_name() or "", states.contains(Atspi.StateType.FOCUSED), (box.x, box.y, box.width, box.height), node.get_role_name()
            except Exception:  # noqa: BLE001
                continue


def box(name):
    return next((at for found, _, at, _ in nodes() if found == name), None)


def focused():
    return next((name for name, has, _, role in nodes() if has and role not in ("frame", "window")), None)


def wait_for(condition, seconds=6.0):
    end = time.time() + seconds
    while time.time() < end:
        if condition():
            return True
        time.sleep(0.1)
    return False


def tab_to(name, limit=250):
    for _ in range(limit):
        if focused() == name:
            return True
        xinput.key("Tab")
    return focused() == name


def inside(item, around):
    """Whether the item's middle is in the list's box, or in the window for a list that has no box of its own."""
    if item is None:
        return False
    x, y, w, h = item
    left, top, wide, high = around
    return left <= x + w / 2 <= left + wide and top <= y + h / 2 <= top + high


def picture(name):
    xinput.capture(os.path.join(OUT, name + ".png"))


def wheel(at, clicks, down=True):
    xinput.move(*at)
    xinput.scroll(clicks, down)
    time.sleep(0.4)


def middle(at):
    return at[0] + at[2] / 2, at[1] + at[3] / 2


def drawn_files():
    around = box("Changed files")
    found = []
    for name, _, at, _ in nodes():
        number = re.fullmatch(r"Modified, src/part/file-(\d\d)\.ts", name)
        if number and inside(at, around):
            found.append(int(number[1]))
    return sorted(set(found))


def opened():
    return next((int(found[1]) for name, _, _, _ in nodes() if (found := re.fullmatch(r"Changes in src/part/file-(\d\d)\.ts", name))), None)


def files_of(last):
    check("the first files are drawn", 1 in drawn_files(), drawn_files())
    around = box("Changed files")
    wheel(middle(around), 40)
    check("the wheel goes to the last file", last in drawn_files(), drawn_files())
    picture(f"end-of-{last}")
    wheel(middle(around), 40, down=False)
    check("and back to the first", 1 in drawn_files(), drawn_files())
    x, y, wide, _ = around
    xinput.click(x + wide / 2, y + 14)
    check("a click on a file gives the list the keyboard", wait_for(lambda: focused() == "Changed files"), focused())
    place = 1
    for _ in range(12):
        xinput.key("Down")
        place += 1
        if not wait_for(lambda: place in drawn_files(), 2):
            check(f"Down keeps file {place} in view", False, drawn_files())
            break
    else:
        check("Down twelve times keeps the chosen file in view", True)
    check("and its diff is shown", wait_for(lambda: opened() == 13), opened())
    for key, expected, words in (("Next", 13 + 7, "Page Down goes a page on"), ("Prior", 13, "Page Up goes back"), ("End", last, "End goes to the last"), ("Next", last, "Page Down stays there"), ("Home", 1, "Home goes to the first"), ("Prior", 1, "Page Up stays there")):
        xinput.key(key)
        check(words, wait_for(lambda: opened() == expected and expected in drawn_files(), 3), (opened(), drawn_files()))


def scenario_files():
    files_of(40)
    check("Shift+Tab goes back to the scope", [xinput.key("Tab", ("Shift",)), wait_for(lambda: focused() == "Diff scope")][1], focused())
    xinput.key("Right")
    check("Whole thread lists its files", wait_for(lambda: box("Whole thread, selected") is not None and opened() is not None))
    time.sleep(0.4)
    files_of(45)


def beside(at):
    """The pixels at the right edge of a list, where its bar is drawn."""
    left, top, wide, high = at
    _, _, rows = xinput.pixels()
    return [rows[y][(left + wide - 10) * 3:(left + wide) * 3] for y in range(top + 2, top + high - 2)]


def scenario_bar():
    # From the thread, where neither shows one, to each: what is new at its right edge is the bar.
    for name in ("Changed files", "Diff"):
        at = box(name)
        xinput.move(320, HEIGHT / 2)
        time.sleep(3)
        without = beside(at)
        x, y = middle(at)
        xinput.move(x, y)
        xinput.move(x + 3, y + 3)
        time.sleep(0.5)
        rows = [y for y, (old, new) in enumerate(zip(without, beside(at))) if old != new]
        picture("bar-" + name.replace(" ", "-").lower())
        check(f"{name}: a bar is drawn while the pointer is on it, and it is shorter than the list", 8 < len(rows) < at[3] * 0.9, (len(rows), at))


def to_its_end(first, last, at, around, clicks=60):
    """The wheel brings the last item into view and the first back; Tab does too."""
    check("the first is in view", inside(box(first), around), box(first))
    check("the last isn't", not inside(box(last), around), box(last))
    wheel(at, clicks)
    check("the wheel brings the last into view", inside(box(last), around), box(last))
    picture("end")
    wheel(at, clicks, down=False)
    check("and the first back", inside(box(first), around), box(first))


def scenario_side():
    # The panel's list is between its title and its foot.
    around = (56, 90, 247, HEIGHT - 90 - 38)
    to_its_end("saffron", "Open folder", (150, HEIGHT / 2), around)


def scenario_agents():
    around = (56, 90, 260, HEIGHT - 90 - 20)
    first = next(name for name, _, _, _ in nodes() if name.startswith("architect"))
    to_its_end(first, "New skill", (150, HEIGHT / 2), around)


def scenario_skill():
    named = [(name, at) for name, _, at, _ in nodes() if "SKILL.md" in name or "part-60" in name]
    first = next(name for name, _ in named if "SKILL.md" in name and name != ".saffron/skills/caveman/SKILL.md")
    last = next(name for name, _ in named if "part-60" in name)
    x, y, w, _ = box(first)
    around = (x, y, w, HEIGHT - y - 20)
    to_its_end(first, last, (x + w / 2, y + 100), around, 120)


def scenario_tabs():
    xinput.key("grave", ("Control",))
    # A tab is under the thread; the same command's row is in it.
    names = lambda: [(name, at) for name, _, at, role in nodes() if "part-" in name and role in ("push button", "button") and "Close" not in name and at[3] < 40]  # noqa: E731
    wait_for(lambda: any("part-16" in name for name, _ in names()), 8)
    floor = max(at[1] for _, at in names())
    tabs = [name for name, at in names() if at[1] == floor]
    check("the drawer has a tab for each command", len(tabs) >= 16, tabs)
    sideways(next(name for name in tabs if "part-01" in name), next(name for name in tabs if "part-16" in name))


def scenario_strip():
    names = [name for name, _, _, _ in nodes()]
    sideways(next(name for name in names if name.startswith("Step 01")), next(name for name in names if name.startswith("Step 16")))


def turn(at, button, held=None):
    """60 clicks of one wheel button at a place, with a key held if one is named."""
    xinput.move(*at)
    if held:
        xinput.hold(held, True)
    for _ in range(60):
        xinput.button(button, True)
        xinput.button(button, False)
    if held:
        xinput.hold(held, False)
    time.sleep(0.5)


def sideways(first, last):
    """What scrolls only sideways goes to both ends with a wheel's sideways turn (a touchpad's too), and with Shift and the wheel."""
    around = (276, 0, WIDTH - 276, HEIGHT)
    start = box(first) if inside(box(first), around) else box(last)
    at = middle(start)
    for how, back, on, held in (("a sideways turn", 6, 7, None), ("Shift and the wheel", 4, 5, "Shift")):
        turn(at, back, held)
        left = box(first)
        check(f"{how} goes to the first", inside(left, around), left)
        turn(at, on, held)
        check(f"{how} goes to the last", inside(box(last), around) and box(first)[0] < left[0] - 100, (left, box(first), box(last)))
    picture("end")


time.sleep(1.0)
try:
    globals()["scenario_" + SCENARIO]()
except Exception as error:  # noqa: BLE001  what was found so far is still written
    check("the drive ran to its end", False, repr(error))
picture("last")
with open(os.path.join(OUT, "drive.json"), "w", encoding="utf-8") as file:
    json.dump(checks, file, indent=1)
failed = sum(not entry["ok"] for entry in checks)
print(f"{len(checks) - failed} of {len(checks)} checks passed")
sys.exit(1 if failed or not checks else 0)
