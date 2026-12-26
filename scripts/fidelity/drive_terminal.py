#!/usr/bin/env python3
"""Drives a thread's terminal drawer (feature 0044) on the fake engine, whose command begins and ends when a word is typed in the message.

Run by check-terminal.sh, never directly. Scenarios:
  pointer  the header's button opens it; a command runs; the wheel leaves its end and "Jump to the end" goes back; a drag selects three lines, Shift and a press more;
           the button puts them on the message, the chip's x takes them away, and again, and Send sends them; the splitter is dragged, and a double click sets it back;
           a tab's x closes it; the row's "open in terminal" brings it back
  keys     the same with no pointer at all: Ctrl+Shift+T, the text, Shift with keys, Ctrl+A, Ctrl+C, the tabs, the splitter, Escape
  waiting  (terminal-waiting-long) Return on "Waiting for you", pressed again and again, brings the keyboard to the card and answers nothing; a press on a button does
  tall     (terminal-waiting-tall) the same with a card higher than the thread can be at 960x640: its top is shown, and nothing allows before all of it was
  unseen   (terminal-waiting-unseen) a command higher than any window: nothing allows it by pointer, key or assistive technology before "Show it" has shown it all; then a new press does
  leaving  (terminal-waiting-long) pressed with the pointer, the keyboard stays in the drawer; and a wheel turned as the card comes is not fought
Each step waits for what is shown to say so. Writes <out-dir>/drive.json; exits non-zero when a check fails.
"""
import json
import os
import subprocess
import sys
import time

if os.environ.get("SAFFRON_FIDELITY_INNER") != "1":
    sys.exit("drive_terminal: run this through scripts/fidelity/check-terminal.sh; it sends synthetic input")

import gi  # noqa: E402

gi.require_version("Atspi", "2.0")
from gi.repository import Atspi  # noqa: E402

import xinput  # noqa: E402

OUT, SCENARIO = sys.argv[1], sys.argv[2]
MESSAGE, OUTPUT, SEND = "Message this thread", "Output of npm test -- providers", "Send selection to thread"
TAB = "{}, npm test -- providers, Run by an agent, read only"
CHIP = "Remove npm test -- providers, {} lines from the terminal"
ROW = "npm test -- providers, open in terminal"
SPLITTER, JUMP, EMPTY = "Terminal height", "Jump to the end", "Commands that agents run in this thread show here. You can open a shell of your own too."
LAST = "Output: PASS  test/case-119.test.ts"  # the last line but one: every tenth is a long one
HEIGHT = 232
UNSEEN, SHOW = "Part of this command is out of view.", "Show it"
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


def shown():
    """(node, name, focused) of everything that is showing."""
    desktop = Atspi.get_desktop(0)
    for index in range(desktop.get_child_count()):
        child = desktop.get_child_at_index(index)
        if child is None or "affron" not in (child.get_name() or ""):
            continue
        for node in walk(child):
            try:
                states = node.get_state_set()
                if states.contains(Atspi.StateType.SHOWING):
                    yield node, node.get_name() or "", states.contains(Atspi.StateType.FOCUSED) and node.get_role_name() not in ("frame", "window")
            except Exception:  # noqa: BLE001
                continue


def names():
    return [name for _, name, _ in shown() if name]


def has(name):
    return name in names()


def focused():
    return next((name for _, name, focus in shown() if focus), None)


def largest(name):
    """The box of the largest part with that name: a card and the title in it have the same one."""
    boxes = [Atspi.Component.get_extents(node, Atspi.CoordType.WINDOW) for node, found, _ in shown() if found == name]
    return max(((box.x, box.y, box.width, box.height) for box in boxes), key=lambda box: box[2] * box[3], default=None)


def box_of(name):
    """Where the last part with that name is: the window's own Maximise comes before the drawer's."""
    last = None
    for node, found, _ in shown():
        if found == name:
            last = Atspi.Component.get_extents(node, Atspi.CoordType.WINDOW)
    return last and (last.x, last.y, last.width, last.height)


def middle(name):
    x, y, width, height = box_of(name)
    return x + width / 2, y + height / 2


def wait_for(condition, seconds=15.0):
    end = time.time() + seconds
    while time.time() < end:
        if condition():
            return True
        time.sleep(0.1)
    return False


def comes(name, what):
    check(what, wait_for(lambda: has(name)), names()[-30:])


def goes(name, what):
    check(what, wait_for(lambda: not has(name)), name)


def settles_on(name, what):
    check(what, wait_for(lambda: focused() == name, 6.0), focused())


def click(name, what):
    """
    One press on the middle of `name`, once it has stood where it is longer than a guarded button refuses a press. The wait is a time and not a signal
    because what it outlasts is one: CardPointerGuard counts 400 ms from the paint, and the app tells nobody when they are over. A test of the guard itself
    is in TerminalViewTests, with a clock of its own.
    """
    if not wait_for(lambda: has(name)):
        check(what, False, f"{name} is not shown")
        return
    time.sleep(0.6)
    xinput.click(*middle(name))
    check(what, True)


def tab_to(name, what, back=False, limit=60):
    for _ in range(limit):
        if focused() == name:
            break
        before = focused()
        xinput.key("Tab", ("Shift",) if back else ())
        wait_for(lambda: focused() != before, 2)
    check(what, focused() == name, focused())


def drawer_height():
    """The drawer's own box: the largest part named Terminal, as the header's button has the name too."""
    boxes = [Atspi.Component.get_extents(node, Atspi.CoordType.WINDOW) for node, name, _ in shown() if name == "Terminal"]
    return max((box.height for box in boxes), default=0)


def drawer_is(expected, what):
    check(what, wait_for(lambda: abs(drawer_height() - expected) <= 1, 6.0), drawer_height())


def picture(name):
    xinput.capture(os.path.join(OUT, name + ".png"))


def text_of(number):
    return f"PASS  test/case-{number:03}.test.ts"


def line(number):
    """The line's name: a printed line is named as output."""
    return "Output: " + text_of(number)


def in_view(name, cut=1):
    """Drawn within the text's own box, but for so many px: rows just past the view are there too."""
    box, text = box_of(name), box_of(OUTPUT)
    return bool(box and text and box[1] >= text[1] - cut and box[1] + box[3] <= text[1] + text[3] + cut)


def visible_line(skip=1):
    """The number of a line some way down the view, with two more after it in view."""
    numbers = [number for number in range(1, 120) if number % 10 not in (0, 8, 9) and in_view(line(number)) and in_view(line(number + 2))]
    return numbers[min(skip, len(numbers) - 1)] if numbers else None


def type_word(word):
    for character in word:
        xinput.key(character)


def begins():
    """The message has the keyboard."""
    type_word("go")
    comes(TAB.format("running"), "a tab opens for the command that runs")
    check("its end stays in view as it prints", wait_for(lambda: in_view(LAST)), names()[-12:])
    check("and there is no Jump to the end", not has(JUMP))


def ends():
    type_word("end")
    comes(TAB.format("exited with code 1"), "the tab says how the command ended")


def scenario_pointer():
    if not has("Terminal"):
        click("More", "in a narrow window Terminal is in the More menu")
    click("Terminal", "Terminal is pressed")
    comes(EMPTY, "the drawer is open and empty")
    drawer_is(HEIGHT, "at its first height")
    xinput.click(*middle(MESSAGE))
    settles_on(MESSAGE, "the message has the keyboard")
    begins()
    picture("runs")

    x, y = middle(OUTPUT)
    xinput.move(x, y)
    for _ in range(6):
        xinput.scroll(1, down=False)
    comes(JUMP, "the wheel leaves the end, and the way back is offered")
    check("the end is out of view", wait_for(lambda: not in_view(LAST)))
    picture("scrolled")
    click(JUMP, "Jump to the end is pressed")
    check("the end is in view again", wait_for(lambda: in_view(LAST)))
    goes(JUMP, "and Jump to the end is gone")

    first = visible_line(0)
    check("three lines are in view", first is not None)
    x0, y0, _, h0 = box_of(line(first))
    _, y2, _, h2 = box_of(line(first + 2))
    xinput.drag(x0 + 40, y0 + h0 / 2, x0 + 90, y2 + h2 / 2)
    comes("3 lines selected", "a drag selects three lines")
    settles_on(OUTPUT, "the text has the keyboard")
    picture("selected")
    click(SEND, "Send selection is pressed")
    comes(CHIP.format(3), "the lines are a chip on the message")
    settles_on(MESSAGE, "and the message has the keyboard")
    goes("3 lines selected", "the selection is gone")
    picture("chip")
    click(CHIP.format(3), "the chip's x is pressed")
    goes(CHIP.format(3), "the chip is gone")

    first = visible_line(0)
    x0, y0, _, h0 = box_of(line(first))
    xinput.click(x0 + 40, y0 + h0 / 2)
    comes("1 line selected", "a press selects one line")
    _, y1, _, h1 = box_of(line(first + 1))
    xinput.hold("Shift", True)
    xinput.click(x0 + 40, y1 + h1 / 2)
    xinput.hold("Shift", False)
    comes("2 lines selected", "Shift and a press take the lines between")
    click(SEND, "Send selection is pressed again")
    comes(CHIP.format(2), "two lines are on the message")
    settles_on(MESSAGE, "the message has the keyboard again")
    ends()
    click("Send", "Send is pressed")
    comes("npm test -- providers, 2 lines from the terminal", "the sent message has the chip")
    goes(CHIP.format(2), "and the composer has none")
    picture("sent")

    before = drawer_height()
    x, y, width, _ = box_of(SPLITTER)
    if xinput.height() >= 900:
        xinput.drag(x + width / 2, y + 2, x + width / 2, y - 98)
        drawer_is(before + 100, "a drag of the splitter makes the drawer 100 px higher")
        picture("higher")
        x, y, width, _ = box_of(SPLITTER)
        xinput.double_click(x + width / 2, y + 2)
        drawer_is(HEIGHT, "a double click on it sets the first height back")
    else:
        xinput.drag(x + width / 2, y + 2, x + width / 2, y + 400)
        drawer_is(140, "the splitter goes no lower than 140")
        # The "+" makes the bar of tabs 1.3 px higher, which the text loses here: of a line's 20.4 px, what is cut is over or under its letters.
        first = next((number for number in range(1, 120) if in_view(line(number), 3) and in_view(line(number + 1), 3)), None)
        check("two lines are in view there", first is not None, first)
        x0, y0, _, h0 = box_of(line(first or 1))
        xinput.click(x0 + 40, y0 + h0 / 2)
        comes("1 line selected", "a line is selected in the lowest drawer")
        check("and two are still in view", wait_for(lambda: in_view(line(first or 1), 3) and in_view(line((first or 1) + 1), 3)), box_of(OUTPUT))
        drawer_is(140, "which is as high as it was")
        picture("lowest-selected")
        xinput.key("Escape")
        goes("1 line selected", "Escape lets the line go")

    click("Maximise", "Maximise is pressed")
    comes("Restore", "the drawer is maximised")
    goes(MESSAGE, "over the composer")
    picture("maximised")
    xinput.click(*middle(OUTPUT))
    xinput.key("End")
    check("How it ended is under the last line", wait_for(lambda: in_view("Saffron: exited with code 1")))
    picture("maximised-end")
    click("Restore", "Restore is pressed")
    comes(MESSAGE, "the composer is back")

    x, y, width, height = box_of("Close npm test -- providers")
    xinput.click(x + width / 2, y + height / 2)
    check("a press on the lock as the x comes there leaves the tab", has(TAB.format("exited with code 1")))
    xinput.move(*middle(TAB.format("exited with code 1")))
    time.sleep(0.6)
    picture("tab-under-pointer")
    click("Close npm test -- providers", "the tab's x is pressed")
    comes(EMPTY, "the last tab is closed")
    xinput.move(*middle(MESSAGE))
    xinput.move(box_of(MESSAGE)[0] + 100, 200)

    def row_is_seen():
        xinput.scroll(2, down=False)
        box = box_of(ROW)
        return bool(box and box[1] > 110)

    check("the row offers the terminal", wait_for(row_is_seen), box_of(ROW))
    click(ROW, "the row's open in terminal is pressed")
    comes(TAB.format("exited with code 1"), "its tab is back")
    settles_on(OUTPUT, "with the keyboard on its text")
    click("Close terminal", "Close is pressed")
    goes(OUTPUT, "the drawer is closed")


def clipboard():
    return subprocess.run(["xclip", "-selection", "clipboard", "-o"], capture_output=True, text=True, timeout=5).stdout


def scenario_keys():
    tab_to(MESSAGE, "Tab reaches the message")
    xinput.key("t", ("Control", "Shift"))
    comes(EMPTY, "Ctrl+Shift+T opens the drawer from the message")
    settles_on(MESSAGE, "and leaves the keyboard there")
    begins()
    ends_later = visible_line(0)
    check("lines are in view", ends_later is not None)
    tab_to(OUTPUT, "Tab reaches the text")
    picture("text-focus")
    xinput.key("Prior")
    comes(JUMP, "Page Up leaves the end")
    xinput.key("End")
    goes(JUMP, "End goes back to it")
    xinput.key("Prior")
    comes(JUMP, "Page Up leaves it again")
    tab_to(JUMP, "Tab reaches Jump to the end")
    xinput.key("Return")
    goes(JUMP, "Return goes back to it")
    settles_on(OUTPUT, "and the text has the keyboard")
    xinput.key("Up", ("Shift",))
    comes("1 line selected", "Shift+Up begins a selection at the last line in view")
    xinput.key("Up", ("Shift",))
    xinput.key("Up", ("Shift",))
    comes("3 lines selected", "and takes two more")
    xinput.key("Escape")
    goes("3 lines selected", "Escape lets them go")
    check("the text keeps the keyboard", focused() == OUTPUT, focused())
    xinput.key("a", ("Control",))
    comes("120 lines selected", "Ctrl+A selects them all")
    xinput.key("Home", ("Shift",))
    comes("1 line selected", "Shift+Home takes the selection's end to the first line")
    xinput.key("Down", ("Shift",))
    xinput.key("Down", ("Shift",))
    comes("3 lines selected", "Shift+Down twice makes it three")
    picture("selected-by-keys")
    xinput.key("c", ("Control",))
    expected = "\n".join(text_of(number) for number in (1, 2, 3))
    check("Ctrl+C copies the three lines", wait_for(lambda: clipboard() == expected, 6.0), len(clipboard()))
    tab_to(SEND, "Tab reaches Send selection")
    xinput.hold("Return", True)
    comes(CHIP.format(3), "Return, held, puts the three lines on the message")
    settles_on(MESSAGE, "and the message has the keyboard")
    time.sleep(1.5)  # Many repeats of the key: what must not come has no signal.
    xinput.hold("Return", False)
    check("and what is held down sends nothing", has(CHIP.format(3)), names()[-12:])
    tab_to(CHIP.format(3), "Shift+Tab reaches the chip's x", back=True)
    picture("chip-focus")
    tab_to(MESSAGE, "Tab goes back to the message")
    ends()
    xinput.key("Return")
    comes("npm test -- providers, 3 lines from the terminal", "Return sends them")
    goes(CHIP.format(3), "and the composer has none")

    strip = f"Commands, {TAB.format('exited with code 1')}"
    tab_to(SPLITTER, "Shift+Tab reaches the splitter", back=True)
    before = drawer_height()
    for _ in range(2):
        xinput.key("Down")
    drawer_is(max(140, before - 32), "Down twice makes the drawer 32 px lower, and never under 140")
    picture("splitter-focus")
    tab_to(strip, "the tabs are one stop", back=True)
    picture("tabs-focus")
    xinput.key("Delete")
    comes(EMPTY, "Delete closes the tab")
    settles_on(MESSAGE, "and the message has the keyboard")
    tab_to(ROW, "Shift+Tab reaches the row's open in terminal", back=True)
    xinput.key("Return")
    settles_on(OUTPUT, "Return opens its tab, with the keyboard on its text")
    xinput.key("Escape")
    settles_on(MESSAGE, "Escape goes to the message")
    xinput.key("t", ("Control", "Shift"))
    goes(OUTPUT, "Ctrl+Shift+T closes the drawer")
    check("and the message keeps the keyboard", focused() == MESSAGE, focused())


CARD = "The agent wants to run a command"


def thread_box():
    """The transcript's own box: the widest part that scrolls (GTK gives it no name)."""
    boxes = [Atspi.Component.get_extents(node, Atspi.CoordType.WINDOW) for node, _, _ in shown() if node.get_role_name() == "scroll pane"]
    return max(((box.x, box.y, box.width, box.height) for box in boxes), key=lambda box: box[2], default=None)


def in_thread(name):
    """Whether what is named lies whole inside the transcript's box."""
    inner, outer = largest(name), thread_box()
    return bool(inner and outer and inner[3] > 0 and outer[1] <= inner[1] and inner[1] + inner[3] <= outer[1] + outer[3])


def scenario_waiting():
    comes("Waiting for you", "the maximised drawer says that the agent waits")
    tab_to("Waiting for you", "Tab reaches Waiting for you on the maximised drawer")
    for _ in range(3):  # Typed ahead: a fresh press each, 0.12 s apart, none of them meant for the card.
        xinput.key("Return")
    settles_on(CARD, "Return brings the keyboard to the card itself")
    check("the card is whole inside the thread's place", in_thread(CARD), f"{largest(CARD)} in {thread_box()}")
    check("and so is Allow once", in_thread("Allow once"), f"{box_of('Allow once')} in {thread_box()}")
    picture("card")
    for key in ("Return", "space", "Return", "space"):
        xinput.key(key)
    time.sleep(1.0)  # What must not come has no signal.
    check("no key on the card answers it", has("Allow once") and focused() == CARD, focused())
    check("nor moves it", in_thread(CARD), largest(CARD))
    order = []
    for _ in range(4):
        before = focused()
        xinput.key("Tab")
        wait_for(lambda: focused() != before, 3)
        order.append(focused())
    check("Tab goes to the card's buttons in its order", order == ["npm install --save-dev msw", "Allow once", "Always allow this exact command", "Deny"], order)
    tab_to("Allow once", "Shift+Tab goes back to Allow once", back=True, limit=4)
    xinput.key("Tab")
    xinput.key("Tab", ("Shift",))
    xinput.key("Return")
    goes("Allow once", "Return on the button the user went to answers at once: the card was long on screen")


def scenario_tall():
    """A card of 435 px (the 424 of the review and the rest of a line): whole at 1440x900, and at 960x640 higher than the thread can be."""
    comes("Waiting for you", "the maximised drawer says that the agent waits")
    tab_to("Waiting for you", "Tab reaches Waiting for you on the maximised drawer")
    xinput.key("Return")
    settles_on(CARD, "Return brings the keyboard to the card itself")
    card, thread = largest(CARD), thread_box()
    check("the card is higher than 424 px in the smallest window", xinput.height() >= 900 or card[3] >= 424, card)
    check("its top is shown", thread[1] <= card[1] <= thread[1] + 1 or in_thread(CARD), f"{card} in {thread}")
    picture("card")
    if xinput.height() < 900:
        check("and its buttons are out of view", not in_thread("Allow once"), f"{box_of('Allow once')} in {thread}")
    xinput.key("Tab")
    wait_for(lambda: focused() != CARD, 3)
    # From the command Tab goes to what shows the rest of it, never to a button that allows what was never in view (infosec M-4).
    xinput.key("Tab")
    if xinput.height() < 900:
        # Show it comes into view with the keyboard on it, and that can be all there was to show: the line goes, and the keyboard to the card.
        check("Tab goes from the command to Show it, not to Allow once", wait_for(lambda: focused() in (SHOW, CARD), 6), focused())
        show_all()
        settles_on(CARD, "once all was shown the keyboard goes to the card")
        tab_to("Allow once", "and Tab reaches Allow once")
    settles_on("Allow once", "Allow once has the keyboard")
    time.sleep(1.0)  # What must not come has no signal.
    check("and is in view", in_thread("Allow once"), f"{box_of('Allow once')} in {thread_box()}")
    xinput.key("Return")
    goes("Allow once", "Return on it, seen, answers")


def node_of(name):
    return next((node for node, found, _ in shown() if found == name), None)


def allows(name):
    """Whether the button can be pressed, as an assistive technology is told, and what it is told after its name."""
    node = next((node for node, found, _ in shown() if found == name and node.get_role_name() in ("button", "push button")), None)
    return bool(node and node.get_state_set().contains(Atspi.StateType.SENSITIVE)), (node.get_help_text() or "") if node else None


def show_all():
    """Return on Show it, again and again, until all was shown; how often it took."""
    presses = 0
    while has(UNSEEN) and presses < 40:
        here = focused()
        if here != SHOW and not has(UNSEEN):
            break  # The rest was seen meanwhile: the line went, and the keyboard to the card.
        check("the keyboard stays on Show it", here == SHOW, here)
        before = largest(CARD)
        xinput.key("Return")
        presses += 1
        wait_for(lambda: not has(UNSEEN) or largest(CARD) != before, 3)
        time.sleep(0.6)  # A part counts once it has been in view for 250 ms, which nothing shows.
    return presses


def scenario_unseen():
    comes("Waiting for you", "the maximised drawer says that the agent waits")
    tab_to("Waiting for you", "Tab reaches Waiting for you on the maximised drawer")
    xinput.key("Return")
    settles_on(CARD, "Return brings the keyboard to the card itself")
    comes(UNSEEN, "the card says that a part of the command is out of view")
    xinput.key("End")
    check("End shows its buttons", wait_for(lambda: in_thread("Allow once"), 5), f"{box_of('Allow once')} in {thread_box()}")
    picture("held")
    time.sleep(1.0)  # What must not come has no signal.
    check("and what glided by on the way, in a fifth of a second, is not taken for seen", has(UNSEEN))
    for name in ("Allow once", "Always allow this exact command"):
        ready, why = allows(name)
        check(f"{name} is held back and says why", not ready and UNSEEN in why, (ready, why))
        click(name, f"{name} is pressed with the pointer")
        try:
            Atspi.Action.do_action(node_of(name), 0)
        except Exception as refused:  # noqa: BLE001  a button that is held back may offer no action
            print(f"     no action: {refused}")
    ready, _ = allows("Deny")
    check("Deny is not", ready)
    time.sleep(1.0)  # What must not come has no signal.
    check("neither answers", has("Allow once") and has(UNSEEN))
    order = []
    for _ in range(12):
        xinput.key("Tab")
        time.sleep(0.2)
        order.append(focused())
        if order[-1] == SHOW:
            break
    check("by key Show it comes before any button that allows", order[-1] == SHOW and not any("llow" in (name or "") for name in order), order)
    picture("show")
    shown_first = show_all()
    check("Show it goes through the command a view at a time", 2 <= shown_first < 40, shown_first)
    goes(UNSEEN, "and the line goes once all was shown")
    settles_on(CARD, "the keyboard goes to the card, not to a button that allows")
    xinput.key("Return")
    time.sleep(1.0)
    check("Return typed on answers nothing", has("Allow once"))
    picture("shown")
    check("Allow once can be pressed", allows("Allow once")[0] and UNSEEN not in allows("Allow once")[1], allows("Allow once"))
    if xinput.height() < 900:
        tab_to("Allow once", "Tab reaches Allow once")
        time.sleep(1.0)
        xinput.key("Return")
    else:
        xinput.key("End")
        check("End shows the buttons again", wait_for(lambda: in_thread("Allow once"), 5), f"{box_of('Allow once')} in {thread_box()}")
        click("Allow once", "Allow once is pressed with the pointer")
    goes("Allow once", "a new press answers")


def scenario_leaving():
    """The pointer on a button that has the keyboard, and a user who scrolls away as the card comes."""
    comes("Waiting for you", "the maximised drawer says that the agent waits")
    tab_to("Waiting for you", "Tab reaches Waiting for you on the maximised drawer")
    click("Waiting for you", "Waiting for you is pressed with the pointer")
    settles_on("Terminal height", "the keyboard waits in the drawer")
    xinput.key("Return")
    time.sleep(1.0)  # What must not come has no signal.
    check("where Return does nothing", has(CARD) and focused() == "Terminal height", focused())
    tab_to("Maximise", "Tab reaches Maximise")
    xinput.key("Return")
    comes("Waiting for you", "the drawer is maximised again")
    tab_to("Waiting for you", "Tab reaches Waiting for you again")
    xinput.key("Return")
    wait_for(lambda: not has("Waiting for you"), 3)
    xinput.scroll(12, down=False)
    time.sleep(1.0)
    check("a wheel turned as the card comes is not fought", not in_thread("Allow once"), f"{box_of('Allow once')} in {thread_box()}")


Atspi.init()
tree = []
try:
    {"pointer": scenario_pointer, "keys": scenario_keys, "waiting": scenario_waiting, "tall": scenario_tall, "unseen": scenario_unseen, "leaving": scenario_leaving}[SCENARIO]()
finally:
    picture("end")
    with open(os.path.join(OUT, "drive.json"), "w") as handle:
        json.dump({"scenario": SCENARIO, "checks": checks, "tree": names()}, handle, indent=1)
failed = [entry for entry in checks if not entry["ok"]]
print(f"{len(checks) - len(failed)} of {len(checks)} checks passed")
sys.exit(1 if failed else 0)
