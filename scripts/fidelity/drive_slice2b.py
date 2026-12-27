#!/usr/bin/env python3
"""Reads slice 2b's approval card over AT-SPI and answers it from the keyboard (feature 0003, section 6.3).

Run through run-headless.sh on an approval fixture, never directly:

  GTK_A11Y=atspi WM=kwin_x11 SCREEN_W=1700 SCREEN_H=1100 \
    AFTER_READY='python3 scripts/fidelity/drive_slice2b.py "$OUT" allow' \
    scripts/fidelity/run-headless.sh <out-dir> --fidelity-fixture waiting-approval

Scenarios (the fixture each needs is in check-slice2b.sh):
  allow       the tree's roles and names, nothing on the card focused at the start, the Tab order Allow once,
              Always allow, Deny, then the composer; Enter on Allow once: the card goes and the row runs
  always      Space on Always allow: the card goes and the row runs
  deny-note   text typed in the composer and Enter: a Deny with the note; the row is denied with its tail
  enter-empty Enter in an empty composer answers nothing: the card stays (D-19)
  queue       two-waiting: "1 more waiting"; Space on Deny moves the card to the second request
  no-offer    waiting-approval-no-offer: no Always allow is drawn
  connection  waiting-connection (feature 0039): the card for a connection's tool: its names, no tooltip over it, nothing that allows
              until Show it went through all of it, a box before its Copy and each button in order, Enter on Allow this tool in this thread, and
              Enter on the cut-off call's row, which opens it
  names       waiting-connection: every button's description is its name as it is now, the footer's says whether it is connected, and
              neither an icon's button nor a heading shows its name as GTK's tooltip
  connection-long  waiting-connection-long: the same card with 8,000 lines of the server's text, in the smallest window: the text is in
              a box that scrolls by its own keys, Ctrl+End lets nothing through that was never in view, Show it goes on in the box, and Deny,
              reached with Tab, is drawn inside the window and answers
  connection-read  waiting-connection-numbered: a text of 60 numbered lines is read to its end and each line is looked for in the pixels: with Page Down, and in
              the forms +show with "Show it", +wheel with the wheel; nothing allows before all of it was drawn, and then Allow once answers. +row
              reads the result of an opened call in the same box
  box         message-box and message-box-new-thread (issues #83 and #84): the box is as high as its lines, from its form's least to six, then it
  box-new     scrolls with the caret in view; deleted, it is its least again; and with its text set from code twice the app still answers
  press       two-waiting (feature 0041, D-37): the second click of a double click never answers the next request, nor does one the window gets to
              late, Allow once pressed when it is seen answers
  action      waiting-approval: an assistive program's action answers at once
  commit      changes-ws-done, with Push off: the second click meant for Commit never pushes, nor does one the window gets to late; Push pressed when it is
              seen does, and Enter on Commit commits and a second Enter pushes nothing
  (press and commit are run in the smallest window too)
Writes <out-dir>/drive.json; exits non-zero when a check fails. The fixture's fakes answer as the engine would.

GTK 4 names a container only when it has a role that can be named: Saffron.Platform.Linux makes a content view or
border in the accessible tree a group (Corrections/GenericContainersHaveNoAccessibleName.cs), so the tool rows, the
card and its command box are checked as named groups.
"""
import json
import os
import re
import signal
import subprocess
import sys
import time

if os.environ.get("SAFFRON_FIDELITY_INNER") != "1":
    sys.exit("drive_slice2b: run this through scripts/fidelity/run-headless.sh; it sends synthetic input")

import gi  # noqa: E402

gi.require_version("Atspi", "2.0")
from gi.repository import Atspi  # noqa: E402

import xinput  # noqa: E402
from reading import Reading  # noqa: E402

OUT = sys.argv[1]
SCENARIO, *FORMS = (sys.argv[2] if len(sys.argv) > 2 else "allow").split("+")
LATE = "late" in FORMS
KEYS = "keys" in FORMS
APP_PID = int(os.environ.get("APP_PID", "0"))
BUTTONS = ("push button", "button")
GROUPS = ("grouping", "group", "panel")
CARD = "The agent wants to run a command"
ALLOW = "Allow once"
ALWAYS = "Always allow this exact command"
DENY = "Deny"
COMPOSER = "Message this thread"
NEW_THREAD = "Task"
FOOTER = "Anthropic, Claude token, connected. Open Providers"
INSTALL = "npm install --save-dev msw"
WAITING_ROW = f"Bash {INSTALL}, waiting for you"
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


def labels():
    return [entry["name"] for entry in entries() if entry["role"] == "label"]


def focused_name():
    return next((entry["name"] for entry in entries() if entry["focused"] and entry["role"] not in ("frame", "window")), None)


def tab_to(name, limit=80):
    seen = []
    for presses in range(limit):
        # What a press of Tab went to can still be on its way into view, and only what is in view is told.
        end = time.time() + 3.0
        while (at := focused_name()) is None and presses > 0 and time.time() < end:
            time.sleep(0.05)
        seen.append((at or "")[:40])
        if at == name:
            return presses
        xinput.key("Tab")
        time.sleep(0.08)
    print("  never on it, but on:", seen, flush=True)
    return -1


def wait_for(condition, seconds=6.0):
    end = time.time() + seconds
    while time.time() < end:
        if condition():
            return True
        time.sleep(0.2)
    return False


def card_gone():
    return named(CARD, GROUPS) is None and named(ALLOW, BUTTONS) is None


def windows():
    """The X windows the app shows now: a tooltip of GTK's own is one more."""
    tree = subprocess.run(["xwininfo", "-root", "-tree"], capture_output=True, text=True, check=True).stdout
    ids = [line.split()[0] for line in tree.splitlines() if line.strip().startswith("0x")]
    infos = [(wid, subprocess.run(["xwininfo", "-id", wid], capture_output=True, text=True, check=False).stdout) for wid in ids]
    return {wid: info for wid, info in infos if "IsViewable" in info}


def corner():
    """Where the app's window begins on the screen: the largest window that is not the screen's own size."""
    def number(info, label):
        return int(re.search(re.escape(label) + r":\s+(-?\d+)", info).group(1))

    sizes = [(number(info, "Width") * number(info, "Height"), number(info, "Absolute upper-left X"), number(info, "Absolute upper-left Y"))
             for info in windows().values() if "saffron" in info.splitlines()[1].lower()]
    return max(sizes)[1:]


def tooltip_over(name, roles, across=0.5, down=0.5):
    """Rests the pointer in the named control, at a part of its size, for longer than GTK waits; whether GTK drew a tooltip."""
    left, top = corner()
    box = next(node for node in walk() if node.get_name() == name and node.get_role_name() in roles).get_extents(Atspi.CoordType.WINDOW)
    xinput.move(left + 2, top + 700, 0.8)
    before = set(windows())
    for step in (6, 3, 0):
        xinput.move(left + box.x + box.width * across + step, top + box.y + box.height * down, 0.2)
    time.sleep(1.5)
    record.setdefault("hovers", {})[name] = [left, top, box.x, box.y, box.width, box.height]
    xinput.capture(f"{OUT}/hover-{len(checks)}.png")
    return bool(set(windows()) - before)


def tree_checks(always=ALWAYS):
    tree = entries()
    record["tree"] = [entry for entry in tree if entry["name"]]
    check("the waiting row is a group with its name", named(WAITING_ROW, GROUPS) is not None, WAITING_ROW)
    check("the card is a group named by its title", named(CARD, GROUPS) is not None)
    check("the card's title is read", CARD in labels())
    check("the command box is named by the command", named(f"Command: {INSTALL}", GROUPS) is not None)
    for button in (ALLOW, always, DENY):
        entry = named(button, BUTTONS)
        check(f"{button} is a button with that name", entry is not None and entry["sensitive"], entry)
    check("the card says the agent is paused", "The agent is paused" in labels())
    check("the composer is there and asks for another way", named(COMPOSER) is not None and "Or tell the agent to do it another way" in labels())


def scenario_allow():
    time.sleep(1.0)
    tree_checks()
    check("nothing on the card has focus by itself", focused_name() not in (ALLOW, ALWAYS, DENY), focused_name())
    presses = tab_to(ALLOW)
    check("Tab reaches Allow once", presses >= 0, presses)
    order = []
    for _ in range(3):
        xinput.key("Tab")
        time.sleep(0.15)
        order.append(focused_name())
    check("Tab goes on to Always allow, Deny, then the composer", order == [ALWAYS, DENY, COMPOSER], order)
    tab_to(ALLOW)
    xinput.key("Return")
    check("Enter on Allow once answers: the card goes", wait_for(card_gone))
    check("the row runs", wait_for(lambda: named(f"Bash {INSTALL}, running", GROUPS) is not None))


def scenario_always():
    time.sleep(1.0)
    check("Tab reaches Always allow", tab_to(ALWAYS) >= 0)
    xinput.key(" ")
    check("Space on Always allow answers: the card goes", wait_for(card_gone))
    check("the row runs", wait_for(lambda: named(f"Bash {INSTALL}, running", GROUPS) is not None))


def scenario_deny_note():
    time.sleep(1.0)
    check("Tab reaches the composer", tab_to(COMPOSER) >= 0)
    xinput.text("use a fake timer")
    xinput.key("Return")
    check("Enter with text denies: the card goes", wait_for(card_gone))
    check("the row is denied", wait_for(lambda: named(f"Bash {INSTALL}, denied", GROUPS) is not None))
    check("the row's tail carries the note", wait_for(lambda: "Denied: use a fake timer" in labels()))


def scenario_enter_empty():
    time.sleep(1.0)
    check("Tab reaches the composer", tab_to(COMPOSER) >= 0)
    xinput.key("Return")
    time.sleep(1.5)
    check("Enter in an empty composer answers nothing: the card stays", named(CARD, GROUPS) is not None and named(WAITING_ROW, GROUPS) is not None)


def scenario_queue():
    time.sleep(1.0)
    check("the count of requests behind is read", "1 more waiting" in labels(), labels())
    check("the card shows the oldest", named("Command: echo a", GROUPS) is not None)
    check("Tab reaches Deny", tab_to(DENY) >= 0)
    xinput.key(" ")
    check("Space on Deny moves the card to the next request", wait_for(lambda: named("Command: echo b", GROUPS) is not None))
    check("nothing more waits behind it", wait_for(lambda: "1 more waiting" not in labels()))
    check("the first row is denied by you", wait_for(lambda: "Denied by you" in labels()))


def scenario_no_offer():
    time.sleep(1.0)
    check("Allow once and Deny are drawn", named(ALLOW, BUTTONS) is not None and named(DENY, BUTTONS) is not None)
    check("no Always allow is drawn", not any(entry["name"].startswith("Always allow") for entry in entries()))


def text_box(name):
    """A box of a text from outside: its own extents, and those of the text that scrolls in it."""
    box = next((node for node in walk() if node.get_name() == name and node.get_role_name() in GROUPS), None)
    if box is None:
        return None
    of = lambda node: node.get_extents(Atspi.CoordType.WINDOW)
    # The heading and Copy are labels in it too, of one line each.
    text = max((node for node in walk(box) if node.get_role_name() == "label"), key=lambda node: of(node).height, default=None)
    return (of(box).x, of(box).y, of(box).width, of(box).height), (of(text).x, of(text).y, of(text).width, of(text).height) if text else None


def allows(name):
    """Whether the button can be pressed: until everything on the card was in view it is drawn disabled."""
    node = named(name, BUTTONS)
    return node is not None and node["sensitive"]


def named_box(start):
    return next((node.get_name() for node in walk() if (node.get_name() or "").startswith(start) and node.get_role_name() in GROUPS), None)


def scenario_connection():
    time.sleep(1.0)
    title = "developer wants to use notes"
    in_thread = "Allow this tool in this thread"
    accept = "Allow from now on"
    waiting = "Tool notes \u00b7 append, waiting for you"
    cut_off = "Tool notes \u00b7 append, cut off"
    record["tree"] = [entry for entry in entries() if entry["name"]]
    check("the card is a group named by its title and the tool", named(f"{title}: append", GROUPS) is not None)
    check("what the server says and the input are boxes with a name that isn't their text",
          all(named_box(start) for start in ("The server's description, ", "What the tool takes, ", "Input, ")), [entry["name"][:60] for entry in entries() if entry["role"] in GROUPS])
    check("the input is read whole", any(name.startswith('{"note":"Review') and name.endswith('without the fix."}') for name in labels()), labels())
    check("each box has its Copy", all(named(f"Copy {what} as it is shown", BUTTONS) for what in ("the server's description", "what the tool takes", "the input")))
    check("the waiting row is a group with its name", named(waiting, GROUPS) is not None)
    check("the cut-off call says it may have taken effect", "Cut off. It may have taken effect." in labels())
    check("the card says what is to be read first", all(any(name.startswith(start) for name in labels()) for start in ("An earlier call of this tool was cut off", "This tool changed since you set it to Allow")), labels())
    check("nothing on the card has focus by itself", focused_name() not in (ALLOW, accept, in_thread, DENY), focused_name())
    check("the needs-you pill has the tooltip it is given", tooltip_over("1 needs you", BUTTONS))
    check("a button with a text has none", not tooltip_over(DENY, BUTTONS))
    check("nothing allows while a part of the card was never in view", not allows(ALLOW) and not allows(accept) and not allows(in_thread) and allows(DENY))
    check("going through its boxes with Tab brings all of it into view", tab_to(ALLOW) >= 0 and allows(accept) and allows(in_thread), focused_name())
    check("Tab reaches the cut-off call", tab_to(cut_off) >= 0, focused_name())
    xinput.key("Return")
    check("Enter opens it", wait_for(lambda: named(f"{cut_off}, input and result shown") is not None))
    check("the focus stays on it", focused_name() == f"{cut_off}, input and result shown", focused_name())
    check("and says who allowed the call", wait_for(lambda: "You allowed this call once." in labels()), labels())
    time.sleep(0.5)
    xinput.capture(f"{OUT}/opened.png")
    check("Tab goes to a box before its Copy", tab_to(named_box("What the tool takes, ")) >= 0, focused_name())
    xinput.key("Tab")
    time.sleep(0.15)
    check("then to its Copy", focused_name() == "Copy what the tool takes as it is shown", focused_name())
    xinput.capture(f"{OUT}/copy.png")
    check("Tab reaches Allow once", tab_to(ALLOW) >= 0)
    order = []
    for _ in range(4):
        xinput.key("Tab")
        time.sleep(0.15)
        order.append(focused_name())
    check("Tab goes on in the order drawn, then to the composer", order == [accept, in_thread, DENY, COMPOSER], order)
    check("Tab reaches Allow this tool in this thread", tab_to(in_thread) >= 0)
    time.sleep(0.6)
    xinput.key("Return")
    check("Enter on it answers: the card goes", wait_for(lambda: named(in_thread, BUTTONS) is None))


def button_names():
    """Each button's name and description, as a screen reader gets them."""
    return [(node.get_name() or "", node.get_description() or "") for node in walk()
            if node.get_role_name() in BUTTONS and node.get_state_set().contains(Atspi.StateType.SHOWING)]


def scenario_names():
    time.sleep(1.0)
    said = record["buttons"] = button_names()
    footer = [pair for pair in said if pair[0].endswith("Open Providers")]
    check("the footer says that it is connected", footer == [(FOOTER, FOOTER)], footer)
    check("no button's description is another text than its name", [pair for pair in said if pair[1] not in ("", pair[0])] == [], [pair for pair in said if pair[1] not in ("", pair[0])])
    check("an icon's button has no tooltip of GTK's beside the one Saffron draws", not tooltip_over("More", BUTTONS))
    row = "Tool notes \u00b7 append, cut off"
    tab_to(row)
    xinput.key("Return")
    opened = f"{row}, input and result shown"
    check("a button's description follows its name", wait_for(lambda: (opened, opened) in button_names()), [pair for pair in button_names() if pair[0].startswith(row)])
    check("Tab reaches Agents and skills", tab_to("Agents and skills") >= 0)
    xinput.key("Return")
    heading = lambda: next((node.get_name() for node in walk() if node.get_role_name() == "heading" and re.fullmatch(r"Agents, \d+", node.get_description() or "")), None)
    check("the agents' heading is read", wait_for(lambda: heading() is not None))
    check("no tooltip lies over a heading", not tooltip_over(heading(), ("heading",)))


def inside_window(name):
    """Whether the named button is drawn whole inside the window (AT-SPI's box, in the window's own coordinates)."""
    window = next(node for node in walk() if node.get_role_name() in ("frame", "window"))
    size = window.get_extents(Atspi.CoordType.WINDOW)
    box = next(node for node in walk() if node.get_name() == name and node.get_role_name() in BUTTONS).get_extents(Atspi.CoordType.WINDOW)
    record.setdefault("boxes", {})[name] = [box.x, box.y, box.width, box.height, size.width, size.height]
    return box.height > 0 and box.y >= 0 and box.y + box.height <= size.height and box.x >= 0 and box.x + box.width <= size.width


def scenario_connection_long():
    time.sleep(2.0)
    accept = "Allow from now on"
    check("the card says how much there is to read", any("on 8,0" in name and "Read all of it before you accept it." in name for name in labels()), [name[:120] for name in labels()])
    for name in ("Show it", DENY):
        check(f"Tab reaches {name}", tab_to(name) >= 0, focused_name())
        time.sleep(0.5)
        check(f"{name} is in the window", inside_window(name), record["boxes"][name])
    takes = named_box("What the tool takes, ")
    check("Tab reaches the box", tab_to(takes) >= 0, focused_name())
    time.sleep(0.5)
    box, text = text_box(takes)
    record["box"] = [box, text]
    check("a long text is in a box at most 320 high under its heading", box[3] <= 360 and text[3] > 100_000, (box, text))
    xinput.capture(f"{OUT}/box.png")
    top = lambda: text_box(takes)[1][1]
    at = top()
    xinput.key("Next")
    check("Page Down scrolls it a page", wait_for(lambda: 250 < at - top() < 320), at - top())
    xinput.key("Prior")
    check("Page Up goes back", wait_for(lambda: abs(at - top()) < 2), at - top())
    xinput.key("Down")
    check("an arrow scrolls it a step", wait_for(lambda: 20 < at - top() < 60), at - top())
    xinput.key("End", ("Control",))
    check("Ctrl+End goes to its end", wait_for(lambda: abs(top() + text[3] - (box[1] + box[3])) < 30), (top(), text, box))
    time.sleep(1.0)
    xinput.capture(f"{OUT}/end.png")
    check("what it jumped over was never in view: nothing allows", not allows(ALLOW) and not allows(accept))
    xinput.key("Home", ("Control",))
    check("Ctrl+Home goes to its beginning", wait_for(lambda: abs(at - top()) < 2), at - top())
    check("Tab reaches Show it again", tab_to("Show it") >= 0, focused_name())
    before = top()
    for _ in range(4):
        xinput.key("Return")
        time.sleep(0.6)
    check("Show it goes on in the box", top() != before, (before, top()))
    check("and nothing allows yet", not allows(ALLOW) and not allows(accept))
    check("Tab goes round to Deny again", tab_to(DENY) >= 0, focused_name())
    time.sleep(0.5)
    check("Deny is in the window again", inside_window(DENY), record["boxes"][DENY])
    xinput.capture(f"{OUT}/deny.png")
    xinput.key(" ")
    check("Space on Deny answers: the card goes", wait_for(lambda: named(accept, BUTTONS) is None))


def edges(node):
    box = node.get_extents(Atspi.CoordType.WINDOW)
    return box.x, box.y, box.x + box.width, box.y + box.height


def scrollers_over(node):
    """What scrolls it, from the inside out."""
    found = []
    while (node := node.get_parent()) is not None:
        if node.get_role_name() == "scroll pane":
            found.append(node)
    return found


def scenario_connection_read():
    time.sleep(1.5)
    # The screen is as large as the window, which begins where it does.
    left, top = 0, 0
    box_name = "What the tool takes, "
    if "row" in FORMS:
        check("Tab reaches the cut-off call", tab_to("Tool notes \u00b7 append, cut off") >= 0, focused_name())
        xinput.key("Return")
        box_name = "Result, "
        check("Enter opens it", wait_for(lambda: named_box(box_name) is not None))
        time.sleep(0.5)
    box = named_box(box_name)
    group = next(node for node in walk() if node.get_name() == box and node.get_role_name() in GROUPS)
    text = next(node for node in walk(group) if node.get_role_name() == "label" and node.get_name().startswith("Line 01 of 60"))
    panes = scrollers_over(text)
    reading = Reading()
    record["places"] = []

    def look(name):
        """Looks at what is still now; returns where the text is, and whether anything allows."""
        time.sleep(0.7)
        shown = [edges(pane) for pane in panes]
        x0, y0, x1, y1 = max(e[0] for e in shown), max(e[1] for e in shown), min(e[2] for e in shown), min(e[3] for e in shown)
        _, begin, _, end = edges(text)
        high = (end - begin) / 60
        may = "row" not in FORMS and (allows(ALLOW) or allows("Allow from now on") or allows("Allow this tool in this thread"))
        if y1 > y0:
            # Where the letters are, 310 px of it: the tooltip of a button in the header can hang into the box beside them.
            reading.look((left + x0 + 2, top + y0, left + x0 + 342, top + y1), {number + 1: (top + begin + round(number * high), top + begin + round((number + 1) * high)) for number in range(60)})
        else:
            reading.known |= set(range(1, 61))
        xinput.capture(f"{OUT}/read-{name}.png")
        record["places"].append([name, begin, y0, y1, may, len(reading.seen)])
        if may:
            check("nothing allowed before every line had been drawn", reading.unseen == [], reading.unseen)
        return edges(text)[1], may

    def go(name):
        """Tab to it, with a look at each stop: the card moves on the way, and what stays in view there is seen."""
        for turn in range(40):
            look(f"tab{turn}")
            if focused_name() == name:
                return True
            xinput.key("Tab")
            time.sleep(0.08)
        return False

    if "show" in FORMS:
        check("Tab reaches Show it", go("Show it"), focused_name())
        at, may = look("0")
        for turn in range(1, 60):
            if may:
                break
            xinput.key("Return")
            at, may = look(str(turn))
        check("Show it brings all of it into view", may)
    elif "wheel" in FORMS:
        go(box)
        x0, y0, x1, y1 = edges(panes[0])
        xinput.move(left + (x0 + x1) / 2, top + (max(y0, edges(panes[1])[1]) + min(y1, edges(panes[1])[3])) / 2)
        last = None
        for turn in range(80):
            now = look(str(turn))[0] - edges(panes[0])[1]
            if now == last:
                break
            last = now
            xinput.button(5, True)
            xinput.button(5, False)
    else:
        check("Tab reaches the box", go(box), focused_name())
        last = None
        for turn in range(60):
            now = look(str(turn))[0]
            if now == last:
                break
            last = now
            xinput.key("Next")
    record["inks"] = reading.inks
    check("the text goes to its end", edges(text)[3] <= edges(panes[0])[3] + 1, (edges(text), edges(panes[0])))
    check("every line of it was drawn whole", reading.unseen == [], reading.unseen)
    check("nothing is ever painted over a line inside the box", reading.painted_over == [], reading.painted_over)
    if "row" in FORMS:
        return
    if not allows(ALLOW):
        # The rest of the card, past the box.
        x0, y0, x1, y1 = edges(panes[1])
        xinput.move(left + x0 + 12, top + (y0 + y1) / 2)
        for button in (4, 5):
            for _ in range(60):
                if allows(ALLOW):
                    break
                xinput.button(button, True)
                xinput.button(button, False)
                time.sleep(0.6)
    check("with all of it read, it can be allowed", allows(ALLOW))
    check("Tab reaches Allow once", tab_to(ALLOW) >= 0, focused_name())
    time.sleep(0.6)
    xinput.key("Return")
    check("and Enter answers: the card goes", wait_for(lambda: named(ALLOW, BUTTONS) is None))


def box_edges(name):
    """The top and bottom of the scrolled window around the message box, and of its text; None when it isn't there."""
    for node in walk():
        try:
            if node.get_name() != name or not node.get_state_set().contains(Atspi.StateType.SHOWING):
                continue
            text = Atspi.Component.get_extents(node, Atspi.CoordType.WINDOW)
            around = node.get_parent()
            while around is not None and around.get_role_name() != "scroll pane":
                around = around.get_parent()
            if around is not None:
                box = Atspi.Component.get_extents(around, Atspi.CoordType.WINDOW)
                return (box.y, box.y + box.height), (text.y, text.y + text.height)
        except Exception:  # noqa: BLE001  a node can go away while the tree is read
            continue
    return None


def box_height(name):
    edges = box_edges(name)
    return edges[0][1] - edges[0][0] if edges else None


def box_text(name):
    for node in walk():
        try:
            if node.get_name() == name and node.get_state_set().contains(Atspi.StateType.SHOWING) and node.get_text_iface() is not None:
                return Atspi.Text.get_text(node, 0, Atspi.Text.get_character_count(node))
        except Exception:  # noqa: BLE001
            continue
    return None


def box_is(name, wanted, what):
    settled = wait_for(lambda: box_height(name) is not None and abs(box_height(name) - wanted) <= 1)
    record.setdefault("heights", {})[what] = box_height(name)
    check(f"{what}: the box is {wanted} high", settled, box_edges(name))


def last_letter_shows(name):
    """Whether the end of the text is drawn inside the box: where the last letter is, against the box's edges."""
    edges = box_edges(name)
    for node in walk():
        try:
            if edges and node.get_name() == name and node.get_state_set().contains(Atspi.StateType.SHOWING) and node.get_text_iface() is not None:
                last = Atspi.Text.get_character_extents(node, Atspi.Text.get_character_count(node) - 1, Atspi.CoordType.WINDOW)
                record["last letter"] = (last.y, last.y + last.height, edges)
                return last.height > 0 and edges[0][0] <= last.y and last.y + last.height <= edges[0][1]
        except Exception:  # noqa: BLE001
            continue
    return False


def message_box(name, least, most, line, inset):
    """The form's least and most height, and its text's line and what is above and below it, in GTK's whole pixels (Metrics.Composer)."""
    check("Tab reaches the box", tab_to(name) >= 0, focused_name())
    lines = 0
    for wanted in (1, 3, 6, 8):
        while lines < wanted:
            if lines:
                xinput.key("Return", ("Shift",))
            lines += 1
            xinput.text(f"line {lines}")
        what = "1 line" if lines == 1 else f"{lines} lines"
        box_is(name, max(least, min(line * lines + 2 * inset, most)), what)
        check(f"{what}: the end of the text is in the box", wait_for(lambda: last_letter_shows(name)), record.get("last letter"))
        xinput.capture(f"{OUT}/lines-{lines}.png")
    xinput.key("a", ("Control",))
    xinput.key("BackSpace")
    check("Control A and Backspace empty it", wait_for(lambda: box_text(name) == ""), repr(box_text(name)))
    box_is(name, least, "emptied")
    xinput.text("set")
    check("its text is set from code twice, and the app answers", wait_for(lambda: box_text(name) == "two\nlines"), repr(box_text(name)))
    box_is(name, max(least, 2 * line + 2 * inset), "2 lines set from code")
    xinput.key("End", ("Control",))
    xinput.text("x")
    check("what is typed after it arrives", wait_for(lambda: box_text(name) == "two\nlinesx"), repr(box_text(name)))
    xinput.capture(f"{OUT}/set.png")


def scenario_box():
    message_box(COMPOSER, least=22, most=123, line=20, inset=1)


def scenario_box_new():
    message_box(NEW_THREAD, least=68, most=138, line=22, inset=2)


def node_of(name, roles=BUTTONS):
    """The last that shows with that name: the thread's header has a Commit button too, before the panel's."""
    for node in reversed(list(walk())):
        try:
            if node.get_name() == name and node.get_role_name() in roles and node.get_state_set().contains(Atspi.StateType.SHOWING):
                return node
        except Exception:  # noqa: BLE001  it went away while the tree was read
            continue
    return None


def middle(name):
    left, top = corner()
    box = node_of(name).get_extents(Atspi.CoordType.WINDOW)
    return left + box.x + box.width / 2, top + box.y + box.height / 2


def click_late(at):
    """A click made now that the window gets to once what it shows has long been there."""
    os.kill(APP_PID, signal.SIGSTOP)
    xinput.click(*at, pause=0)
    time.sleep(0.8)
    os.kill(APP_PID, signal.SIGCONT)
    time.sleep(1.0)


def scenario_press():
    time.sleep(1.0)
    check("the card shows the oldest", named("Command: echo a", GROUPS) is not None)
    at = middle(ALLOW)
    if LATE:
        xinput.click(*at, pause=0.12)
        click_late(at)
    else:
        # The second click of a slow double click: what the first one brought is there by now, and nobody has read it.
        xinput.click(*at, pause=0.2)
        xinput.click(*at, pause=1.0)
    check("a click when the card was seen answers it", named("Command: echo a", GROUPS) is None)
    check("the click after it does not answer the next request", named("Command: echo b", GROUPS) is not None)
    xinput.capture(f"{OUT}/next.png")
    xinput.click(*middle(ALLOW))
    check("which a click made when it is seen answers", wait_for(card_gone))


def scenario_action():
    wait_for(lambda: node_of(ALLOW) is not None)
    node_of(ALLOW).get_action_iface().do_action(0)
    check("an assistive program's action answers", wait_for(card_gone))


def scenario_commit():
    push = "Push to origin, as feat/provider-interface"
    wait_for(lambda: node_of("Commit and push") is not None)
    switch = next((entry["name"] for entry in entries() if entry["role"] in (*BUTTONS, "toggle button", "switch") and entry["name"].startswith("Push")), None)
    record["switch"] = switch
    check("Push can be turned off", switch is not None and tab_to(switch) >= 0, switch)
    xinput.key(" ")
    check("so the panel offers Commit", wait_for(lambda: node_of("Commit") is not None and node_of("Commit and push") is None))
    time.sleep(0.6)
    at = middle("Commit")
    if KEYS:
        check("Tab reaches Commit", tab_to("Commit") >= 0)
        xinput.key("Return")
        time.sleep(0.2)
        xinput.key("Return")
        time.sleep(1.0)
    elif LATE:
        xinput.click(*at, pause=0.12)
        click_late(at)
    else:
        # The second click of a slow double click: what the first one brought is there by now, and nobody has read it.
        xinput.click(*at, pause=0.2)
        xinput.click(*at, pause=1.0)
    xinput.capture(f"{OUT}/committed.png")
    check("it commits, and pushes nothing", node_of(push) is not None, [entry["name"] for entry in entries() if entry["role"] in BUTTONS][-8:])
    left, top = middle(push)
    record["places"] = [at, [left, top]]
    check("Push is where Commit was", abs(at[0] - left) < 40 and abs(at[1] - top) < 12, record["places"])
    xinput.click(left, top)
    check("Push pressed when it is seen pushes", wait_for(lambda: node_of(push) is None))
    xinput.capture(f"{OUT}/pushed.png")


SCENARIOS = {
    "press": scenario_press, "action": scenario_action, "commit": scenario_commit,
    "allow": scenario_allow, "always": scenario_always, "deny-note": scenario_deny_note, "enter-empty": scenario_enter_empty,
    "queue": scenario_queue, "no-offer": scenario_no_offer, "connection": scenario_connection,
    "connection-long": scenario_connection_long, "connection-read": scenario_connection_read, "names": scenario_names,
    "box": scenario_box, "box-new": scenario_box_new,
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
