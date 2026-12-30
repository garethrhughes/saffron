#!/usr/bin/env python3
"""Drives the Commit panel from the keyboard, on the fake (feature 0047, round B, AC-4). Run by check-commit-panel.sh, never directly. Scenarios:
  panel    Tab goes through the panel from top to bottom and stops once at each part, to the one filled button
  rule     the review rule in rows: an agent chosen from the list, a condition typed, a reviewer removed, Save; then the suggestion refused
  hooks    hooks that changed refuse a commit: Commit without hooks is reached, is not where the keyboard starts, and the commit it makes pushes nothing
  request  the pull request's title, body and draft switch are reached under their switch, before the footer's button
  full     a publish stop with every warning and a refused commit: the message box shows whole and takes the keyboard, the strips scroll to their first and last line
  fullhooks  the same with hooks that changed: Tab brings Commit without hooks into view from either side, a press on it works, and the stop's two answers stay
Writes <out-dir>/drive.json and a picture of each step; exits non-zero when a check fails.
"""
import json
import os
import sys
import time

if os.environ.get("SAFFRON_FIDELITY_INNER") != "1":
    sys.exit("drive_commit_panel: run this through scripts/fidelity/check-commit-panel.sh; it sends synthetic input")

import gi  # noqa: E402

gi.require_version("Atspi", "2.0")
from gi.repository import Atspi  # noqa: E402

import xinput  # noqa: E402

OUT, SCENARIO = sys.argv[1], sys.argv[2]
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
    """What is shown: its name, role, whether it has the keyboard, and where it is."""
    desktop = Atspi.get_desktop(0)
    for index in range(desktop.get_child_count()):
        application = desktop.get_child_at_index(index)
        if application is None or "affron" not in (application.get_name() or ""):
            continue
        for node in walk(application):
            try:
                states = node.get_state_set()
                if states.contains(Atspi.StateType.SHOWING):
                    yield node, node.get_name() or "", node.get_role_name(), states.contains(Atspi.StateType.FOCUSED), states.contains(Atspi.StateType.SENSITIVE)
            except Exception:  # noqa: BLE001
                continue


def names():
    return [name for _, name, _, _, _ in nodes()]


def says(text):
    return any(text in name for name in names())


def box_of(node):
    box = Atspi.Component.get_extents(node, Atspi.CoordType.WINDOW)
    return box.x, box.y, box.width, box.height


def holder():
    """What has the keyboard, and its name."""
    for node, name, role, has, _ in nodes():
        if has and role not in ("frame", "window"):
            return node, name
    return None, None


def focused():
    return holder()[1]


def wait_for(condition, seconds=10.0):
    end = time.time() + seconds
    while time.time() < end:
        if condition():
            return True
        time.sleep(0.1)
    return False


def tab_to(name, limit=120, back=False):
    passed = []
    for _ in range(limit):
        passed.append(focused())
        if passed[-1] == name:
            return True, passed
        xinput.key("Tab", ("Shift",) if back else ())
    return focused() == name, passed


def reach(name, back=False):
    ok, passed = tab_to(name, back=back)
    check(f"Tab reaches {name}", ok, passed)
    return ok


def press(name, key="space"):
    if reach(name):
        xinput.key(key)


def picture(name):
    xinput.capture(os.path.join(OUT, name + ".png"))


def stops(first, last):
    """From `first` to `last`, the names of the stops, and each step with both its boxes as they are after it, since what scrolls moves; None when `last` never comes."""
    if not reach(first):
        return None
    node, name = holder()
    reached, steps = [name], []
    for _ in range(60):
        xinput.key("Tab")
        next_node, next_name = holder()
        if node is not None and next_node is not None:
            steps.append((name, box_of(node), next_name, box_of(next_node)))
        node, name = next_node, next_name
        reached.append(name)
        if name == last:
            return reached, steps
    return None


def panel(first="View the whole diff", last="Commit and push", within=()):
    walked = stops(first, last)
    check(f"Tab goes from {first} to {last}", walked is not None)
    if walked is None:
        return
    reached, steps = walked
    check("each stop has a name", all(reached), reached)
    check("and comes once", len(set(reached)) == len(reached), reached)
    for part in within:
        check(f"{part} is one of them", any((name or "").startswith(part) for name in reached), reached)
    row = [step for step in steps if abs(step[1][1] - step[3][1]) < 4 and step[3][0] < step[1][0]]
    check("nothing goes back to the left in a row", not row, row)
    print("stops: " + " | ".join(str(name) for name in reached), flush=True)


def scenario_panel():
    check("the panel is there", wait_for(lambda: says("View the whole diff")))
    panel(within=("Message", "Change the review rule"))
    picture("at-the-button")


def scenario_request():
    check("the panel is there", wait_for(lambda: says("View the whole diff")))
    walked, passed = tab_to("Pull request title")
    check("Tab reaches the pull request's title", walked, passed)
    picture("title")
    if reach("Pull request body"):
        def whole():
            at, top, end = box_of(holder()[0]), shown("View the whole diff"), shown("Commit, push and open PR")
            return top[1] + top[3] <= at[1] and at[1] + at[3] <= end[1]
        check("the body's box comes into view whole", wait_for(whole), box_of(holder()[0]))
    panel(last="Commit, push and open PR", within=("Pull request title", "Pull request body", "Open as a draft"))


def scenario_rule():
    check("the rows are there", wait_for(lambda: says("Reviewer triage, this project's own agent")))
    press("Reviewer reviewer")
    check("the list of agents opens", wait_for(lambda: "infosec" in names() or says("infosec")))
    picture("list")
    # Escape or a choice closes it; the choice is made as in every list of the app, with the keyboard.
    ok, passed = tab_to("infosec, Audits a change")
    if not ok:
        ok = next((name for name in passed if name and name.startswith("infosec")), None) is not None
        if ok:
            ok, passed = tab_to(next(name for name in passed if name and name.startswith("infosec")))
    check("Tab reaches infosec in the list", ok, passed)
    if ok:
        xinput.key("Return")
    check("the row is infosec's", wait_for(lambda: "Reviewer infosec" in names()), names())
    if reach("What counts as passing for infosec"):
        xinput.key("a", ("Control",))
        xinput.text("ok")
    press("Remove triage")
    check("triage is gone", wait_for(lambda: "Remove triage" not in names()))
    check("and the word on the project's own agent with it", wait_for(lambda: not says("this project's own agent")))
    press("Add a reviewer")
    check("a row to fill in is there", wait_for(lambda: "Choose an agent" in names()))
    picture("added")
    press("Remove this reviewer")
    press("Save the review rule")
    check("the rows are closed", wait_for(lambda: "Save the review rule" not in names()))
    check("and the suggestion with them (DQ-501)", wait_for(lambda: not says("suggests adding")))
    press("Change the review rule")
    check("it stands behind Change", wait_for(lambda: says("suggests adding")))
    press("Don't add")
    check("the suggestion is gone", wait_for(lambda: not says("suggests adding")))
    picture("saved")


def scenario_hooks():
    check("the refusal is there", wait_for(lambda: "Commit without hooks" in names()))
    check("the keyboard isn't on Commit without hooks", focused() != "Commit without hooks", focused())
    picture("refused")
    press("Commit without hooks")
    check("the commit is made", wait_for(lambda: "Commit without hooks" not in names()), names())
    # The row that says "without hooks" is the engine's, in the thread: the fake writes none, and CommitInThreadTests has it.
    check("the panel says so, and nothing was pushed with it: Push is offered", wait_for(lambda: says("Committed 0101010") and "Push" in names()), names())
    picture("made")


STRIPS = "What to know first"


def shown(name):
    """Where the first thing whose name has this is, or None."""
    return next((box_of(node) for node, found, _, _, _ in nodes() if name in found), None)


def inside(name):
    """Whether it is drawn wholly in the strips, which cut what they scroll."""
    at, strips = shown(name), shown(STRIPS)
    return at is not None and strips is not None and at[1] >= strips[1] - 1 and at[1] + at[3] <= strips[1] + strips[3] + 1


def message_over_strips():
    # The thread's own box, left of the panel, has the same name.
    for _ in range(120):
        node, name = holder()
        if name == "Message" and box_of(node)[0] > shown(STRIPS)[0]:
            break
        xinput.key("Tab")
    else:
        check("Tab reaches the panel's message box", False)
        return
    check("Tab reaches the panel's message box", True)
    here = lambda: box_of(holder()[0])
    print(f"by Tab: message box {here()}", flush=True)
    xinput.key("End", ("Control",))
    xinput.text(" typed")
    check("what is typed is in the message", wait_for(lambda: "typed" in (Atspi.Text.get_text(holder()[0], 0, -1) or "")))
    check("the message box is whole, over the strips", wait_for(lambda: here()[1] >= shown("View the whole diff")[1] + shown("View the whole diff")[3] and here()[1] + here()[3] <= shown(STRIPS)[1]), (here(), shown(STRIPS)))
    print(f"message box {here()}, strips {shown(STRIPS)}", flush=True)
    picture("message")


def scenario_full():
    check("the refusal is there", wait_for(lambda: says("because a check failed")))
    message_over_strips()
    if reach(STRIPS):
        xinput.key("End")
        check("End shows the end of git's reason", wait_for(lambda: inside_end("because a check failed")), (shown("because a check failed"), shown(STRIPS)))
        picture("end")
        xinput.key("Home")
        check("Home shows the first warning", wait_for(lambda: inside("hook")), (shown("hook"), shown(STRIPS)))
        picture("home")
    reach("Finish without publishing")
    reach("Stop")


def inside_end(name):
    at, strips = shown(name), shown(STRIPS)
    return at is not None and strips is not None and strips[1] < at[1] + at[3] <= strips[1] + strips[3] + 1


def scenario_fullhooks():
    check("the refusal is there", wait_for(lambda: "Commit without hooks" in names()))
    picture("refused")
    message_over_strips()
    if reach("Commit without hooks"):
        check("Commit without hooks is brought into view", wait_for(lambda: inside("Commit without hooks")), (shown("Commit without hooks"), shown(STRIPS)))
        picture("button")
    reach("Finish without publishing")
    reach("Stop")
    if reach("Commit without hooks", back=True):
        check("and so it is from below", wait_for(lambda: inside("Commit without hooks")), (shown("Commit without hooks"), shown(STRIPS)))
        xinput.key("space")
        check("the commit is made", wait_for(lambda: "Commit without hooks" not in names()), names())
    picture("made")


Atspi.init()
{"panel": scenario_panel, "rule": scenario_rule, "hooks": scenario_hooks, "request": scenario_request, "full": scenario_full, "fullhooks": scenario_fullhooks}[SCENARIO]()
failed = [one for one in checks if not one["ok"]]
json.dump(checks, open(os.path.join(OUT, "drive.json"), "w"), indent=1)
print(f"{len(checks)} checks, " + ("ok" if not failed else f"{len(failed)} FAILED"))
sys.exit(1 if failed else 0)
