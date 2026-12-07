#!/usr/bin/env python3
"""Drives slice 2c's projects UI over AT-SPI and from the keyboard (feature 0004, sections 9.1 to 9.5).

Run through run-headless.sh on a 2c fixture, never directly:

  GTK_A11Y=atspi WM=kwin_x11 SCREEN_W=1700 SCREEN_H=1100 \
    AFTER_READY='python3 scripts/fidelity/drive_slice2c.py "$OUT" add-project' \
    scripts/fidelity/run-headless.sh <out-dir> --fidelity-fixture new-thread-project

Scenarios (the fixture each needs is in check-slice2c.sh):
  add-project  Open folder… is a button; Ctrl+O opens the chooser (the fixture's fake answers a folder) and the
               project appears in the side panel and its new thread is shown
  location     the location chip opens its list from the keyboard; the list names My checkout with its warning,
               including that commands don't run there (Z-3, DQ-57); arrows move into it; Enter chooses My checkout,
               which hides "from" and the base chip
  base         Space opens the base list; Escape closes it and focus is back on the chip; a base chosen with the
               arrows and Enter is shown on the chip
  delete       delete-worktree-thread: the ⋯ menu's Delete thread… opens the dialog (DQ-23, DQ-50): the thread's title,
               three answers, both warnings with their counts, focus on Cancel; Tab stays in the dialog; Escape is
               Cancel and focus goes back to ⋯; Delete on the focused side-panel row asks too; Delete thread, keep
               worktree deletes the thread
  missing      project-missing: the row is named "fragile, folder missing" and says Missing; in the composer's place,
               the folder isn't there any more, with Remove project (DQ-51); Remove from list is offered; the location chip is the static "In this folder" (DQ-53)
  not-a-repo   new-thread-not-a-repo: "In this folder", static, with the reason on the line under the chips (DQ-53)
  open-location-list, open-base-list, open-project-list, open-delete-prompt   open the state and leave it for
               check-slice2c.sh's capture
Writes <out-dir>/drive.json; exits non-zero when a check fails. The fixture's fakes answer as the engine would.
"""
import json
import os
import sys
import time

if os.environ.get("SAFFRON_FIDELITY_INNER") != "1":
    sys.exit("drive_slice2c: run this through scripts/fidelity/run-headless.sh; it sends synthetic input")

import gi  # noqa: E402

gi.require_version("Atspi", "2.0")
from gi.repository import Atspi  # noqa: E402

import xinput  # noqa: E402

OUT = sys.argv[1]
SCENARIO = sys.argv[2] if len(sys.argv) > 2 else "add-project"
BUTTONS = ("push button", "button")
GROUPS = ("grouping", "group", "panel")
CHECKOUT_WARNING = ("Edits your files directly, with nothing kept to undo them. "
                    "Commands don't run here with this Claude Code version.")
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


def starting(prefix):
    return [entry["name"] for entry in entries() if entry["role"] in BUTTONS and entry["name"].startswith(prefix)]


def labels():
    return [entry["name"] for entry in entries() if entry["role"] == "label"]


def focused_name():
    return next((entry["name"] for entry in entries() if entry["focused"] and entry["role"] not in ("frame", "window")), None)


def tab_to(name, limit=80):
    for presses in range(limit):
        if focused_name() == name:
            return presses
        xinput.key("Tab")
        time.sleep(0.08)
    return -1


def arrow_to(name, key="Down", limit=8):
    for presses in range(limit):
        if focused_name() == name:
            return presses
        xinput.key(key)
        time.sleep(0.12)
    return -1 if focused_name() != name else limit


def wait_for(condition, seconds=6.0):
    end = time.time() + seconds
    while time.time() < end:
        if condition():
            return True
        time.sleep(0.2)
    return False


def scenario_add_project():
    time.sleep(1.0)
    # DQ-48: the row reads "Open folder…".
    entry = button("Open folder\u2026")
    check("Open folder… is a button with that name", entry is not None and entry["sensitive"], entry)
    check("its key cap says Ctrl O", "Ctrl O" in labels(), labels())
    check("no project called orchard yet", button("orchard") is None)
    xinput.key("o", ("Control",))
    check("Ctrl+O opens the chooser and the picked folder is listed as a project", wait_for(lambda: button("orchard") is not None))
    check("its new thread is shown: the project chip names it", wait_for(lambda: len([e for e in entries() if e["name"] == "orchard"]) >= 2),
          [e for e in entries() if e["name"] == "orchard"])
    check("a new thread row is selected under it", button("New thread") is not None)


def open_location_list():
    check("Tab reaches the location chip", tab_to("New worktree") >= 0)
    xinput.key("Return")
    return wait_for(lambda: bool(starting("New worktree, current")))


def scenario_location():
    time.sleep(1.0)
    check("the row reads saffron, in a, New worktree, from, main",
          all(button(name) is not None for name in ("saffron", "New worktree", "Base branch: main")) and "in a" in labels() and "from" in labels(),
          labels())
    check("Enter on the location chip opens its list", open_location_list())
    checkout = f"My checkout. {CHECKOUT_WARNING}"
    check("the list names My checkout with its warning", button(checkout) is not None, starting("My checkout"))
    check("the warning is drawn, with commands that don't run", CHECKOUT_WARNING in labels())
    presses = arrow_to(checkout)
    check("the arrows move into the list to My checkout", presses >= 0, focused_name())
    xinput.key("Return")
    check("Enter chooses it: the chip says My checkout", wait_for(lambda: button("My checkout") is not None))
    check("the list is closed", button(checkout) is None)
    check("from and the base chip are gone", button("Base branch: main") is None and "from" not in labels(), labels())


def scenario_base():
    time.sleep(1.0)
    check("Tab reaches the base chip", tab_to("Base branch: main") >= 0)
    xinput.key(" ")
    check("Space opens the base list", wait_for(lambda: button("main, current") is not None))
    check("it lists the remote base too", button("origin/main") is not None)
    xinput.key("Escape")
    check("Escape closes it", wait_for(lambda: button("main, current") is None))
    check("focus is back on the chip", wait_for(lambda: focused_name() == "Base branch: main"), focused_name())
    xinput.key("Return")
    check("Enter opens it again", wait_for(lambda: button("main, current") is not None))
    check("the arrows reach origin/main", arrow_to("origin/main") >= 0, focused_name())
    xinput.key("Return")
    check("Enter chooses it: the chip shows origin/main", wait_for(lambda: button("Base branch: origin/main") is not None))


TITLE = "Model calls behind a Provider"
DIALOG_BODY = TITLE + " runs in its own worktree. Your project's folder isn't touched either way."
ANSWERS = ("Cancel", "Delete thread, keep worktree", "Delete thread and worktree")


def open_delete_dialog():
    """The thread header's ⋯ button, then Delete thread… in its menu (DQ-23): the dialog of frame Dialogs (DQ-50)."""
    # The menu opens on Events; Delete thread… is the next row (DQ-89), as drive_slice1 reaches it.
    if tab_to("More") < 0:
        return False
    xinput.key("Return")
    if not wait_for(lambda: focused_name() == "Events"):
        return False
    if tab_to("Delete thread\u2026", limit=2) < 0:
        return False
    xinput.key("Return")
    return wait_for(lambda: button("Delete thread, keep worktree") is not None)


def scenario_delete():
    time.sleep(1.0)
    check("the header chip names the branch and its base",
          named("Worktree on branch feat/provider-interface from main", GROUPS) is not None)
    check("the ⋯ menu's Delete thread… opens the dialog", open_delete_dialog(), focused_name())
    check("the dialog asks", "Delete this thread?" in labels(), labels())
    check("its body names the thread", DIALOG_BODY in labels(), labels())
    for name in ANSWERS:
        check(f"{name} is a button", button(name) is not None)
    check("the plain Delete is not offered", button("Delete") is None)
    check("focus rests on Cancel, not on a delete", focused_name() == "Cancel", focused_name())
    check("it counts the uncommitted changes", "The worktree has 3 changes that aren't committed." in labels(), labels())
    check("it warns about the branch's commits", "Branch feat/provider-interface has 3 commits that aren't on any other branch." in labels(), labels())
    order = []
    for _ in range(3):
        xinput.key("Tab")
        time.sleep(0.15)
        order.append(focused_name())
    check("Tab cycles the three answers and stays in the dialog", order == ["Delete thread, keep worktree", "Delete thread and worktree", "Cancel"], order)
    xinput.key("Escape")
    check("Escape is Cancel", wait_for(lambda: button("Cancel") is None and "Delete this thread?" not in labels()))
    check("focus is back on the ⋯ button", wait_for(lambda: focused_name() == "More"), focused_name())
    check("the thread is still there", button(TITLE) is not None)
    check("Tab reaches the thread's side-panel row", tab_to(TITLE) >= 0)
    xinput.key("Delete")
    check("Delete on the focused row asks", wait_for(lambda: button("Delete thread, keep worktree") is not None))
    xinput.key("Escape")
    check("Escape closes it again", wait_for(lambda: button("Cancel") is None))
    check("the dialog opens once more", open_delete_dialog())
    check("Tab reaches Delete thread, keep worktree", tab_to("Delete thread, keep worktree", limit=3) >= 0)
    xinput.key("Return")
    check("the thread is deleted", wait_for(lambda: button(TITLE) is None))


MISSING_SENTENCE = "This project's folder isn't at ~/Documents/fragile any more. Put it back, or remove the project."


def scenario_missing():
    time.sleep(1.0)
    check("the row is named as missing", button("fragile, folder missing") is not None, starting("fragile"))
    # DQ-51: the row's Missing label; the sentence and a Remove project button in the composer's place.
    check("the row says Missing", "Missing" in labels())
    check("the composer says the folder isn't there any more",
          MISSING_SENTENCE in labels(), labels())
    check("Remove project is offered", button("Remove project") is not None)
    check("Remove from list is offered", button("Remove from list") is not None)
    # DQ-53: one place only, so the location chip is static text, not a button, and has no list.
    check("the location chip reads In this folder", "In this folder" in labels(), labels())
    check("it is not a button", button("In this folder") is None and button("My checkout") is None)
    # Delta 2026-12-07, DQ-53: the reason is DQ-51's sentence, which the composer's place already says, so it is said once.
    check("the reason is said once, in the composer's place", labels().count(MISSING_SENTENCE) == 1, labels())


def scenario_not_a_repo():
    time.sleep(1.0)
    check("the location chip reads In this folder, and is not a button", "In this folder" in labels() and button("In this folder") is None, labels())
    check("there is no New worktree and no base", button("New worktree") is None and not starting("Base branch"))
    check("the reason is the line under the chips", "Not a git repository, so the agent works in this folder directly." in labels(), labels())


def scenario_open_location_list():
    time.sleep(1.0)
    check("the location list is open for the capture", open_location_list())


def scenario_open_base_list():
    # DQ-48: the base list always has its filter, with Local and Remote sections.
    time.sleep(1.0)
    check("Tab reaches the base chip", tab_to("Base branch: main") >= 0)
    xinput.key("Return")
    check("the base list is open for the capture", wait_for(lambda: button("main, current") is not None))


def scenario_open_project_list():
    # DQ-8, DQ-48: the projects, the Scratchpad with its second line, then Open folder….
    time.sleep(1.0)
    # The side panel's row is also named saffron: reach the location chip, then step back to the project chip.
    check("Tab reaches the location chip", tab_to("New worktree") >= 0)
    xinput.key("Tab", ("Shift",))
    time.sleep(0.2)
    check("Shift+Tab reaches the project chip", focused_name() == "saffron", focused_name())
    xinput.key("Return")
    check("the project list is open for the capture", wait_for(lambda: button("saffron, current") is not None))
    check("it ends with Open folder…", bool(starting("Open folder…")), starting("Open"))


def scenario_open_delete_prompt():
    time.sleep(1.0)
    check("the dialog is open for the capture", open_delete_dialog())


SCENARIOS = {
    "open-location-list": scenario_open_location_list, "open-delete-prompt": scenario_open_delete_prompt,
    "open-base-list": scenario_open_base_list, "open-project-list": scenario_open_project_list,
    "add-project": scenario_add_project, "location": scenario_location, "base": scenario_base, "delete": scenario_delete,
    "missing": scenario_missing, "not-a-repo": scenario_not_a_repo,
}

Atspi.init()
try:
    SCENARIOS[SCENARIO]()
finally:
    record["tree"] = [entry for entry in entries() if entry["name"]]
    with open(f"{OUT}/drive.json", "w") as handle:
        json.dump(record, handle, indent=1)
failed = [entry for entry in checks if not entry["ok"]]
print(f"{len(checks) - len(failed)} of {len(checks)} checks passed")
sys.exit(1 if failed else 0)
