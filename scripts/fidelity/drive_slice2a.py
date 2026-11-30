#!/usr/bin/env python3
"""Reads slice 2a's tool rows and failure card over AT-SPI and works the card from the keyboard (AC-24).

Run through run-headless.sh on the failed-after-tools fixture, never directly:

  GTK_A11Y=atspi WM=kwin_x11 SCREEN_W=1700 SCREEN_H=1100 \
    AFTER_READY='python3 scripts/fidelity/drive_slice2a.py "$OUT" retry' \
    scripts/fidelity/run-headless.sh <out-dir> --fidelity-fixture failed-after-tools

Scenarios: "retry" (the tree's roles and names, then Tab to Retry from here and press Enter) and "stop" (Tab
to Stop the thread and press Space). Writes <out-dir>/drive.json; exits non-zero when a check fails. The
fixture's fakes answer Retry and Stop as the engine would, so what the keys did shows in the window.

OWED lines are not checks and never pass: GTK 4 follows ARIA's naming rules, and every MAUI layout, content
view and border on this backend is a widget of the generic role, whose name is prohibited, so a tool row's
"{tool} {target}, {status}" and the card's group name cannot reach the tree until a native widget with a row
or group role carries them. What the tree does hold (each row's labels in order, the card's title) is checked.
"""
import json
import os
import sys
import time

if os.environ.get("SAFFRON_FIDELITY_INNER") != "1":
    sys.exit("drive_slice2a: run this through scripts/fidelity/run-headless.sh; it sends synthetic input")

import gi  # noqa: E402

gi.require_version("Atspi", "2.0")
from gi.repository import Atspi  # noqa: E402

import xinput  # noqa: E402

OUT = sys.argv[1]
SCENARIO = sys.argv[2] if len(sys.argv) > 2 else "retry"
BUTTONS = ("push button", "button")
# The failed-after-tools fixture: the WsFailed frame's two rows, then the card.
TOOL_ROWS = ("Edit src/core/session.ts, succeeded", "Bash npm test -- providers, failed")
CARD = "The run stopped part-way through"
RETRY = "Retry from here"
STOP = "Stop the thread"
ERROR_ROW = "The run stopped responding."
# Each row's labels as the tree reads them, in order.
ROW_LABELS = (("Edit", "src/core/session.ts"), ("Bash", "npm test -- providers", "failed", "exit 1"))
checks = []
owed = []
record = {"scenario": SCENARIO, "checks": checks, "owed": owed}


def owe(name, detail=""):
    owed.append({"owed": name, "detail": str(detail)})
    print("OWED " + name + (f": {detail}" if detail else ""))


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
                "role": node.get_role_name(), "name": node.get_name() or "", "description": node.get_description() or "",
                "focused": states.contains(Atspi.StateType.FOCUSED), "showing": states.contains(Atspi.StateType.SHOWING),
                "sensitive": states.contains(Atspi.StateType.SENSITIVE),
            })
        except Exception:  # noqa: BLE001
            continue
    return [entry for entry in found if entry["showing"]]


def named(name, roles=None):
    return next((entry for entry in entries() if entry["name"] == name and (roles is None or entry["role"] in roles)), None)


def focused_name():
    return next((entry["name"] for entry in entries() if entry["focused"] and entry["role"] not in ("frame", "window")), None)


def tab_to(name, limit=80):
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


def in_order(names, wanted):
    """True when wanted appears in names as a run of consecutive entries."""
    return any(tuple(names[start:start + len(wanted)]) == wanted for start in range(len(names)))


def tree_checks():
    tree = entries()
    record["tree"] = [entry for entry in tree if entry["name"] or entry["description"]]
    labels = [entry["name"] for entry in tree if entry["role"] == "label"]
    for row, parts in zip(TOOL_ROWS, ROW_LABELS):
        check(f"tool row is read as its labels in order: {' | '.join(parts)}", in_order(labels, parts))
        if named(row) is None:
            owe(f"tool row named \"{row}\"", "a generic-role container cannot be named on GTK 4")
        else:
            check(f"tool row has a role and name: {row}", True)
    check("the card's title is read", CARD in labels)
    if any(entry["name"] == CARD and entry["role"] != "label" for entry in tree):
        check("the card is a group named by its title", True)
    else:
        owe("the card as a group named by its title", "a generic-role container cannot be named on GTK 4")
    for button in (RETRY, STOP):
        entry = named(button, BUTTONS)
        check(f"{button} is a button with that name", entry is not None and entry["sensitive"], entry)
    check("Switch provider is not drawn", not any(entry["name"] == "Switch provider" for entry in tree))


def scenario_retry():
    time.sleep(1.0)
    tree_checks()
    presses = tab_to(RETRY)
    check("Tab reaches Retry from here", presses >= 0, presses)
    xinput.key("Return")
    check("Enter on Retry from here retries: the card goes", wait_for(lambda: named(RETRY, BUTTONS) is None and named(CARD) is None))
    check("the retry's message is a Retried row", wait_for(lambda: any(entry["name"].startswith("Retried") for entry in entries())))


def scenario_stop():
    time.sleep(1.0)
    presses = tab_to(STOP)
    check("Tab reaches Stop the thread", presses >= 0, presses)
    xinput.key(" ")
    check("Space on Stop the thread stops it: the card goes", wait_for(lambda: named(STOP, BUTTONS) is None and named(CARD) is None))
    check("the error's own row stays", any(entry["name"] == ERROR_ROW for entry in entries()))


SCENARIOS = {"retry": scenario_retry, "stop": scenario_stop}

Atspi.init()
try:
    SCENARIOS[SCENARIO]()
finally:
    with open(f"{OUT}/drive.json", "w") as handle:
        json.dump(record, handle, indent=1)
failed = [entry for entry in checks if not entry["ok"]]
print(f"{len(checks) - len(failed)} of {len(checks)} checks passed; {len(owed)} owed (not checked)")
sys.exit(1 if failed else 0)
