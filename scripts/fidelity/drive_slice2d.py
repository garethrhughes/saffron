#!/usr/bin/env python3
"""Drives slice 2d's Changes panel over AT-SPI and from the keyboard (feature 0005, sections 10.3 and 10.4).

Run through run-headless.sh on a 2d fixture, never directly:

  GTK_A11Y=atspi WM=kwin_x11 SCREEN_W=1700 SCREEN_H=1100 \
    AFTER_READY='python3 scripts/fidelity/drive_slice2d.py "$OUT" keys' \
    scripts/fidelity/run-headless.sh <out-dir> --fidelity-fixture thread-with-changes

The fidelity hooks draw a Changes fixture with the panel open, so each scenario starts from an open panel.
Scenarios (the fixture each needs is in check-slice2d.sh):
  toggle        the Changes button is a button with no key cap (it is in the tooltip); the panel is a region named
                Changes; Ctrl+Shift+D closes it and opens it again; the button does the same from the keyboard
  keys          the scope group, the file list and the diff are three stops, in that order; Right and Left choose
                Whole thread and This round; Down, End and Home move the selection and the diff follows; a row is
                named with its kind; Escape puts focus in the composer and leaves the panel open; Ctrl+Shift+D from
                inside the panel closes it and focus is in the composer
  long          changes-20000-lines: End, Home, Page Down and the arrows move the diff
  not-recorded  changes-not-recorded: the panel says so; open or closed, the Changes button's name says so (DQ-72)
  scratchpad    changes-scratchpad: the button is there and the panel says why it is empty
  empty         changes-no-changes: the sentence, and no file list or diff to stop on
  open-whole-thread, open-second-file, open-focus   leave a state for check-slice2d.sh's capture
  real          no fixture: the real composition on a data folder that holds a thread with real snapshots (section
                14.1; check-slice2d.sh's REAL_* variables say which). The thread is opened from the side panel, the
                panel is closed at start, Ctrl+Shift+D opens it on This round, the scope switch lists Whole thread, a file
                is opened from the keyboard and its lines are git's. Two captures: real-this-round.png and
                real-whole-thread.png
Writes <out-dir>/drive.json; exits non-zero when a check fails. The fixture's fakes answer as the engine would.
"""
import json
import os
import sys
import time

if os.environ.get("SAFFRON_FIDELITY_INNER") != "1":
    sys.exit("drive_slice2d: run this through scripts/fidelity/run-headless.sh; it sends synthetic input")

import gi  # noqa: E402

gi.require_version("Atspi", "2.0")
from gi.repository import Atspi  # noqa: E402

import xinput  # noqa: E402

OUT = sys.argv[1]
SCENARIO = sys.argv[2] if len(sys.argv) > 2 else "keys"
BUTTONS = ("push button", "button")
GROUPS = ("grouping", "group", "panel")
COMPOSER = "Message this thread"
NOT_RECORDED = "Changes from the last turn couldn't be recorded."
# The header's Changes button (frame ThreadHeader) and its name while some changes weren't recorded (DQ-72).
CHANGES = "Changes"
CHANGES_NOT_RECORDED = "Changes, some changes weren't recorded"
checks = []
record = {"scenario": SCENARIO, "checks": checks}


def check(name, ok, detail=""):
    checks.append({"check": name, "ok": bool(ok), "detail": str(detail)})
    print(("ok   " if ok else "FAIL ") + name + (f": {detail}" if detail and not ok else ""))


def app():
    desktop = Atspi.get_desktop(0)
    for index in range(desktop.get_child_count()):
        child = desktop.get_child_at_index(index)
        if child is not None and "affron" in (child.get_name() or ""):
            return child
    return None


def walk(node=None):
    node = node or app()
    if node is None:
        return
    try:
        yield node
        for index in range(node.get_child_count()):
            child = node.get_child_at_index(index)
            if child is not None:
                yield from walk(child)
    except Exception:  # noqa: BLE001  a node can go away while the tree is read
        return


def entries():
    found = []
    for node in walk():
        try:
            states = node.get_state_set()
            found.append({
                "role": node.get_role_name(), "name": node.get_name() or "",
                "focused": states.contains(Atspi.StateType.FOCUSED), "showing": states.contains(Atspi.StateType.SHOWING),
                "sensitive": states.contains(Atspi.StateType.SENSITIVE),
            })
        except Exception:  # noqa: BLE001
            continue
    return [entry for entry in found if entry["showing"]]


def named(name, roles=None):
    return next((entry for entry in entries() if entry["name"] == name and (roles is None or entry["role"] in roles)), None)


def button(name):
    return named(name, BUTTONS)


def group(name):
    return named(name, GROUPS)


def names(roles):
    return [entry["name"] for entry in entries() if entry["role"] in roles and entry["name"]]


def labels():
    return [entry["name"] for entry in entries() if entry["role"] == "label"]


def focused_entry():
    return next((entry for entry in entries() if entry["focused"] and entry["role"] not in ("frame", "window")), None)


def focused_name():
    return next((entry["name"] for entry in entries() if entry["focused"] and entry["role"] not in ("frame", "window")), None)


def tab_to(name, limit=60):
    for presses in range(limit):
        if focused_name() == name:
            return presses
        xinput.key("Tab")
        time.sleep(0.08)
    return -1


def wait_for(condition, seconds=6.0):
    end = time.time() + seconds
    while time.time() < end:
        if condition():
            return True
        time.sleep(0.2)
    return False


def top_of(name):
    """The y of the named group's box in the window, or None when it is not drawn."""
    for node in walk():
        try:
            if (node.get_name() or "") == name and node.get_role_name() in GROUPS:
                return node.get_extents(Atspi.CoordType.WINDOW).y
        except Exception:  # noqa: BLE001
            continue
    return None


def boxes(prefixes, roles):
    """Name and box in the window of every drawn node of those roles whose name starts with one of the prefixes."""
    found = []
    for node in walk():
        try:
            name = node.get_name() or ""
            if node.get_role_name() in roles and name.startswith(prefixes) and node.get_state_set().contains(Atspi.StateType.SHOWING):
                box = node.get_extents(Atspi.CoordType.WINDOW)
                found.append({"name": name, "x": box.x, "y": box.y, "w": box.width, "h": box.height})
        except Exception:  # noqa: BLE001
            continue
    return found


def panel_open():
    return button("This round, selected") is not None or button("Whole thread, selected") is not None


def file_rows():
    return [name for name in names(BUTTONS) if name.split(", ")[0] in ("Modified", "Added", "Deleted")]


def scenario_toggle():
    time.sleep(1.0)
    check("the panel is a region named Changes", group("Changes") is not None, names(GROUPS))
    check("the scope group is named Diff scope", group("Diff scope") is not None, names(GROUPS))
    check("This round is pressed and says so; Whole thread is not", button("This round, selected") is not None and button("Whole thread") is not None, names(BUTTONS))
    entry = button(CHANGES)
    check("Changes is a button with that name", entry is not None and entry["sensitive"], names(BUTTONS))
    check("the view switch names its buttons apart from it", button("Changes view, selected") is not None and button("Events view") is not None, names(BUTTONS))
    check("it has no key cap (DQ-80)", "Ctrl Shift D" not in labels(), labels())
    check("three files are listed, each named with its kind", file_rows() == [
        "Modified, src/core/session.ts", "Modified, src/providers/provider.ts", "Added, test/providers/contract.cancel.test.ts"], file_rows())
    check("the first file's lines are named with their kind first", group("Added: provider: Provider,") is not None and group("Changes in src/core/session.ts") is not None,
          [name for name in names(GROUPS) if ":" in name][:6])
    xinput.key("d", ("Control", "Shift"))
    check("Ctrl+Shift+D closes the panel", wait_for(lambda: not panel_open()))
    check("the region is gone with it", group("Diff scope") is None and not file_rows(), names(GROUPS))
    xinput.key("d", ("Control", "Shift"))
    check("Ctrl+Shift+D opens it again, with its files", wait_for(lambda: panel_open() and len(file_rows()) == 3), file_rows())
    check("Tab reaches the Changes button", tab_to(CHANGES) >= 0, focused_name())
    xinput.key("Return")
    check("Enter on the button closes the panel", wait_for(lambda: not panel_open()))
    xinput.key(" ")
    check("Space on the button opens it", wait_for(panel_open))


def scenario_keys():
    time.sleep(1.0)
    check("Tab reaches the scope group", tab_to("Diff scope") >= 0, focused_name())
    order = [focused_name()]
    for _ in range(2):
        xinput.key("Tab")
        time.sleep(0.15)
        order.append(focused_name())
    record["stops"] = order
    check("the scope group, the file list and the diff are three stops, in that order", order == ["Diff scope", "Changed files", "Diff"], order)
    check("Shift+Tab goes back through them", back_to("Diff scope", 2), focused_name())

    xinput.key("Right")
    check("Right chooses Whole thread, which says it is selected", wait_for(lambda: button("Whole thread, selected") is not None), names(BUTTONS))
    check("Whole thread lists a fourth file, a deleted one", wait_for(lambda: "Deleted, src/core/anthropic-models.ts" in file_rows()), file_rows())
    check("focus stayed on the group", focused_name() == "Diff scope", focused_name())
    xinput.key("Left")
    check("Left chooses This round", wait_for(lambda: button("This round, selected") is not None and len(file_rows()) == 3), file_rows())
    xinput.key(" ")
    check("Space presses the other one", wait_for(lambda: button("Whole thread, selected") is not None))
    xinput.key("Return")
    check("Enter presses the other one again", wait_for(lambda: button("This round, selected") is not None and len(file_rows()) == 3))

    xinput.key("Tab")
    check("Tab moves to the file list", wait_for(lambda: focused_name() == "Changed files"), focused_name())
    xinput.key("Down")
    check("Down selects the second file and the diff follows", wait_for(lambda: group("Changes in src/providers/provider.ts") is not None))
    check("its added line is there", group("Added: models(): Promise<ModelInfo[]>") is not None, [name for name in names(GROUPS) if ":" in name][:8])
    xinput.key("End")
    check("End selects the last file", wait_for(lambda: group("Changes in test/providers/contract.cancel.test.ts") is not None))
    xinput.key("Home")
    check("Home selects the first", wait_for(lambda: group("Changes in src/core/session.ts") is not None))
    check("focus stayed on the list", focused_name() == "Changed files", focused_name())

    xinput.key("Tab")
    check("Tab moves to the diff", wait_for(lambda: focused_name() == "Diff"), focused_name())
    xinput.key("Escape")
    check("Escape puts focus in the composer", wait_for(lambda: focused_name() == COMPOSER), focused_name())
    check("and leaves the panel open", panel_open())

    check("Tab reaches the file list again", tab_to("Changed files") >= 0, focused_name())
    xinput.key("d", ("Control", "Shift"))
    check("Ctrl+Shift+D from inside the panel closes it", wait_for(lambda: not panel_open()))
    check("and focus is in the composer", wait_for(lambda: focused_name() == COMPOSER), focused_name())
    xinput.key("d", ("Control", "Shift"))
    check("Ctrl+Shift+D opens it again and focus stays in the composer", wait_for(panel_open) and focused_name() == COMPOSER, focused_name())

    # Opened by its key from a header button, it gives the keyboard back to that button (DQ-114).
    xinput.key("d", ("Control", "Shift"))
    check("the panel is closed once more", wait_for(lambda: not panel_open()))
    check("Tab reaches the Changes button again", tab_to(CHANGES) >= 0, focused_name())
    xinput.key("d", ("Control", "Shift"))
    check("Ctrl+Shift+D opens it from there", wait_for(panel_open))
    check("Tab goes on into the panel", tab_to("Changed files") >= 0, focused_name())
    xinput.key("d", ("Control", "Shift"))
    check("closed from inside, it gives focus back to the button", wait_for(lambda: not panel_open() and focused_name() == CHANGES), focused_name())
    xinput.key("d", ("Control", "Shift"))
    check("and it opens again", wait_for(panel_open))


def back_to(name, presses):
    for _ in range(presses):
        xinput.key("Tab", ("Shift",))
        time.sleep(0.15)
    return focused_name() == name


def scenario_long():
    time.sleep(1.5)
    first = "Changes in data/fixtures.generated.ts"
    check("the 20,000-line file is open at its top", wait_for(lambda: group(first) is not None))
    # Reach the list before the diff, then one more stop.
    check("Tab reaches the file list", tab_to("Changed files") >= 0, focused_name())
    xinput.key("Tab")
    check("and then the diff, a group", wait_for(lambda: focused_entry() is not None and focused_entry()["name"] == "Diff" and focused_entry()["role"] in GROUPS), focused_entry())
    xinput.key("End")
    check("End goes to the last line", wait_for(lambda: any("id: 19998," in name for name in names(GROUPS))), [name for name in names(GROUPS) if ":" in name][-3:])
    check("the top is no longer drawn", group(first) is None)
    xinput.key("Home")
    check("Home goes back to the first", wait_for(lambda: group(first) is not None))
    before = set(names(GROUPS))
    xinput.key("Next")
    check("Page Down moves a page", wait_for(lambda: group(first) is None and set(names(GROUPS)) != before))
    xinput.key("Prior")
    check("Page Up moves back", wait_for(lambda: group(first) is not None))
    top = top_of(first)
    for _ in range(3):
        xinput.key("Down")
    time.sleep(0.5)
    moved = None if top is None or top_of(first) is None else top - top_of(first)
    record["threeLinesMoved"] = moved
    check("three Down keys move the diff three lines up (61.2 px)", moved is not None and abs(moved - 61.2) <= 2, moved)
    xinput.key("Up")
    time.sleep(0.4)
    back = None if top is None or top_of(first) is None else top - top_of(first)
    check("Up moves it one line back (to 40.8 px)", back is not None and abs(back - 40.8) <= 2, back)


def scenario_not_recorded():
    time.sleep(1.0)
    check("the panel says the last turn's changes could not be recorded", NOT_RECORDED in labels(), labels())
    check("the last round that was recorded is still listed", len(file_rows()) == 3, file_rows())
    check("the Changes button's name says so", button(CHANGES_NOT_RECORDED) is not None, names(BUTTONS))
    xinput.key("d", ("Control", "Shift"))
    check("Ctrl+Shift+D closes the panel", wait_for(lambda: not panel_open()))
    check("with the panel closed the button still says so", button(CHANGES_NOT_RECORDED) is not None, names(BUTTONS))


def scenario_scratchpad():
    time.sleep(1.0)
    sentence = "The Scratchpad has no repository, so changes aren't recorded here."
    check("a Scratchpad thread has the Changes button", button(CHANGES) is not None, names(BUTTONS))
    check("its panel is open and says why it is empty", sentence in labels(), labels())
    check("there is no file to list", not file_rows(), file_rows())


def scenario_empty():
    time.sleep(1.0)
    check("the panel says the round changed nothing", "No changes in this round." in labels(), labels())
    check("Tab reaches the scope group", tab_to("Diff scope") >= 0, focused_name())
    xinput.key("Tab")
    time.sleep(0.2)
    check("with no list the file list and the diff are no stops", focused_name() not in ("Changed files", "Diff"), focused_name())
    check("Tab came back round to the scope group through the rest of the window", tab_to("Diff scope") >= 0, focused_name())
    xinput.key("Right")
    check("Right chooses Whole thread, which says no changes yet", wait_for(lambda: "No changes yet." in labels()), labels())


def open_whole_thread():
    time.sleep(1.0)
    tab_to("Diff scope")
    xinput.key("Right")
    check("Whole thread is shown", wait_for(lambda: button("Whole thread, selected") is not None and len(file_rows()) == 4))
    time.sleep(1.0)


def open_second_file():
    time.sleep(1.0)
    tab_to("Changed files")
    xinput.key("Down")
    check("the second file is shown", wait_for(lambda: group("Changes in src/providers/provider.ts") is not None))


def open_focus():
    time.sleep(1.0)
    check("focus is on the file list", tab_to("Changed files") >= 0, focused_name())


def click_button_starting(prefix):
    """Clicks the first drawn button whose name starts with the prefix. True when there was one."""
    for node in walk():
        try:
            if node.get_role_name() in BUTTONS and (node.get_name() or "").startswith(prefix) and node.get_state_set().contains(Atspi.StateType.SHOWING):
                box = node.get_extents(Atspi.CoordType.SCREEN)
                xinput.click(box.x + box.width // 2, box.y + box.height // 2)
                return True
        except Exception:  # noqa: BLE001
            continue
    return False


def rows_as_drawn():
    """The file rows from the top down. The tree lists pooled row views in the order they were made, which is not the order they are drawn in."""
    return [box["name"] for box in sorted(boxes(("Modified, ", "Added, ", "Deleted, "), BUTTONS), key=lambda box: box["y"])]


def listed(variable):
    """An expectation given as rows separated by '|': "Modified, README.md|Added, notes/new.txt"."""
    return [row for row in os.environ.get(variable, "").split("|") if row]


def scenario_real():
    title = os.environ.get("REAL_THREAD", "")
    this_round, whole, line = listed("REAL_ROUND"), listed("REAL_WHOLE"), os.environ.get("REAL_LINE", "")
    if not (title and this_round and whole and line):
        sys.exit("drive_slice2d: the real scenario needs REAL_THREAD, REAL_ROUND, REAL_WHOLE and REAL_LINE")
    time.sleep(2.0)
    check("the thread is in the side panel", wait_for(lambda: any(name.startswith(title) for name in names(BUTTONS)), 15), names(BUTTONS)[:20])
    check("and opens from it", click_button_starting(title))
    check("the thread has the Changes button", wait_for(lambda: button(CHANGES) is not None, 10), names(BUTTONS)[:20])
    check("the panel is closed at start (O-12)", not panel_open() and not file_rows(), file_rows())
    xinput.key("d", ("Control", "Shift"))
    check("Ctrl+Shift+D opens the panel on This round", wait_for(lambda: button("This round, selected") is not None, 10), names(BUTTONS)[:20])
    check("This round lists what the last turn changed, from the thread's real snapshots", wait_for(lambda: rows_as_drawn() == this_round, 10), rows_as_drawn())
    first = this_round[0].split(", ", 1)[1]
    check("the first file is open and its lines are git's", wait_for(lambda: group("Changes in " + first) is not None and group(line) is not None, 10),
          [name for name in names(GROUPS) if ":" in name][:12])
    record["thisRoundLines"] = [name for name in names(GROUPS) if ": " in name][:40]
    xinput.capture(os.path.join(OUT, "real-this-round.png"))
    check("Tab reaches the scope group", tab_to("Diff scope") >= 0, focused_name())
    xinput.key("Right")
    check("Right chooses Whole thread", wait_for(lambda: button("Whole thread, selected") is not None, 10), names(BUTTONS)[:20])
    check("Whole thread lists everything since the baseline", wait_for(lambda: rows_as_drawn() == whole, 10), rows_as_drawn())
    xinput.key("Tab")
    check("Tab moves to the file list", wait_for(lambda: focused_name() == "Changed files"), focused_name())
    # The file that was open stays open across the two lists (section 10.8), wherever it now is in the list.
    check("the file that was open is still open", group("Changes in " + first) is not None, [name for name in names(GROUPS) if "Changes in" in name])
    xinput.key("Home")
    check("Home opens the first file", wait_for(lambda: group("Changes in " + whole[0].split(", ", 1)[1]) is not None, 10), [name for name in names(GROUPS) if "Changes in" in name])
    xinput.key("Down")
    second = whole[1].split(", ", 1)[1]
    check("Down opens the second file", wait_for(lambda: group("Changes in " + second) is not None, 10), [name for name in names(GROUPS) if "Changes in" in name])
    record["wholeThreadLines"] = [name for name in names(GROUPS) if ": " in name][:40]
    time.sleep(0.5)
    xinput.capture(os.path.join(OUT, "real-whole-thread.png"))
    xinput.key("d", ("Control", "Shift"))
    check("Ctrl+Shift+D closes the panel", wait_for(lambda: not panel_open()))
    xinput.key("d", ("Control", "Shift"))
    check("and opens it again where it was: Whole thread", wait_for(lambda: button("Whole thread, selected") is not None and rows_as_drawn() == whole, 10), rows_as_drawn())


SCENARIOS = {
    "real": scenario_real,
    "toggle": scenario_toggle, "keys": scenario_keys, "long": scenario_long, "not-recorded": scenario_not_recorded,
    "scratchpad": scenario_scratchpad, "empty": scenario_empty,
    "open-whole-thread": open_whole_thread, "open-second-file": open_second_file, "open-focus": open_focus,
}

if SCENARIO not in SCENARIOS:
    sys.exit(f"drive_slice2d: unknown scenario {SCENARIO}")
if not wait_for(lambda: app() is not None, 15):
    sys.exit("drive_slice2d: the app is not on the accessibility bus")
SCENARIOS[SCENARIO]()
record["fileRows"] = boxes(("Modified, ", "Added, ", "Deleted, "), BUTTONS)
record["buttons"] = names(BUTTONS)
record["groups"] = names(GROUPS)[:60]
with open(os.path.join(OUT, "drive.json"), "w", encoding="utf-8") as handle:
    json.dump(record, handle, indent=2, ensure_ascii=False)
failed = [entry for entry in checks if not entry["ok"]]
print(f"{len(checks) - len(failed)} of {len(checks)} checks passed")
sys.exit(1 if failed else 0)
