#!/usr/bin/env python3
"""Drives Settings, Connections from the keyboard on the real engine and a real MCP server (feature 0040, streams B and C).

Run by check-connections.sh, never directly. No key or click but the keyboard's is sent. Scenarios, on one data folder:
  form     issue #86, alone on a data folder of its own: a whole command line and a pasted key in the Add form, undo and redo in both fields, Split it, a value that
           is there from the first start, then a setting left in the file and moved to the keychain
  first    open Settings and Connections, add the test server, see its tools, enter a value it is started again with (what is drawn is compared
           with a redraw of everything at each step), put a tool on Allow
           and read what that means, give it to an agent and take it back again, restart it, and leave it there
  second   after a relaunch: what was set is there, the value is not asked for; then remove it, Cancel first
  project  a project whose file lists a server: nothing starts before Accept, nor by it; Start does; the file changes, the server ends and the
           question is back, with what changed; it is accepted again, and Stop using this file asks
  web      a web server on 127.0.0.1: http refuses a key, a key is held for https, its tools, another address, and it is removed; no key is ever sent in the clear
  import   the file the chooser gives: nothing is chosen, a key is decided about, two are added, and none is started or contacted
  sign-in  feature 0043, on the fake, which contacts nobody and opens nothing: the dialog before the browser, Escape, a client id, waiting, elsewhere and back, Cancel
  sign-in-twice  the same, with a server that takes its time: a double click on Sign in, and on Cancel, counts for the button it was made on and no other
  sign-out the same page signed in: Sign out, with a double click
Writes <out-dir>/drive.json; exits non-zero when a check fails.
"""
import json
import os
import sys
import time

if os.environ.get("SAFFRON_FIDELITY_INNER") != "1":
    sys.exit("drive_connections: run this through scripts/fidelity/check-connections.sh; it sends synthetic input")

import gi  # noqa: E402

gi.require_version("Atspi", "2.0")
from gi.repository import Atspi  # noqa: E402

import xinput  # noqa: E402

OUT, SCENARIO = sys.argv[1], sys.argv[2]
SERVER, SIGNALS, SECRET, HOME = (os.environ[name] for name in ("SERVER", "SIGNALS", "SECRET", "DRIVE_HOME"))
ALLOW_MEANS = "Allow means agents that have this connection use the tool without asking you: better not for one that writes files, runs commands or sends things."
REACH = "Saffron keeps it in your keychain and gives it only to this server, which can pass it on. If the server repeats it in an answer, it is kept in the thread and sent to your model's provider, such as Anthropic. Other programs of yours, such as your other servers, can normally read it while the server runs or your keychain is unlocked."
PROJECT, PROJECT_SIGNALS = os.environ["PROJECT"], os.environ["PROJECT_SIGNALS"]
SHIFTED = '_:~"{}|<>?!@#$%^&*()+'
QUESTION_LEFT, QUESTION_TOP = 624, 128  # where the pane of a question begins: right of the list, under the page's header
SHADE = 32  # of 255, in one colour
checks = []
passed = []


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


def entries():
    desktop = Atspi.get_desktop(0)
    found = []
    for index in range(desktop.get_child_count()):
        child = desktop.get_child_at_index(index)
        if child is None or "affron" not in (child.get_name() or ""):
            continue
        for node in walk(child):
            try:
                states = node.get_state_set()
                if states.contains(Atspi.StateType.SHOWING):
                    found.append({"role": node.get_role_name(), "name": node.get_name() or "", "focused": states.contains(Atspi.StateType.FOCUSED),
                                  "sensitive": states.contains(Atspi.StateType.SENSITIVE)})
            except Exception:  # noqa: BLE001
                continue
    return found


def names():
    return [entry["name"] for entry in entries()]


def says(text):
    return any(text in name for name in names())


def text_of(name):
    """What the field `name` gives a screen reader as its text; None when it isn't there or has none."""
    desktop = Atspi.get_desktop(0)
    for index in range(desktop.get_child_count()):
        child = desktop.get_child_at_index(index)
        for node in walk(child) if child is not None and "affron" in (child.get_name() or "") else ():
            try:
                if node.get_name() == name and node.get_text_iface() is not None:
                    return Atspi.Text.get_text(node, 0, Atspi.Text.get_character_count(node))
            except Exception:  # noqa: BLE001
                continue
    return None


def edges_of(name):
    """The top and bottom of the part `name` in the window; None when it isn't there."""
    box = box_of(name)
    return box and (box.y, box.y + box.height)


def box_of(name):
    """Where the part `name` is in the window; None when it isn't there."""
    desktop = Atspi.get_desktop(0)
    for index in range(desktop.get_child_count()):
        child = desktop.get_child_at_index(index)
        for node in walk(child) if child is not None and "affron" in (child.get_name() or "") else ():
            try:
                if node.get_name() == name:
                    return Atspi.Component.get_extents(node, Atspi.CoordType.WINDOW)
            except Exception:  # noqa: BLE001
                continue
    return None


def focused():
    return next((entry["name"] for entry in entries() if entry["focused"] and entry["role"] not in ("frame", "window")), None)


def wait_for(condition, seconds=15.0):
    end = time.time() + seconds
    while time.time() < end:
        if condition():
            return True
        time.sleep(0.15)
    return False


def tab_to(name, limit=160, back=False):
    """Presses Tab until `name` has focus. False when a whole round does not reach it."""
    passed.clear()
    for _ in range(limit):
        passed.append(focused())
        if passed[-1] == name:
            return True
        xinput.key("Tab", ("Shift",) if back else ())
        time.sleep(0.1)
    return focused() == name


def press(name, what, key="Return", limit=160):
    reached = tab_to(name, limit)
    check(f"Tab reaches {what}", reached, passed)
    if reached:
        xinput.key(key)
        time.sleep(0.2)
    return reached


def settles_on(name, what):
    check(what, wait_for(lambda: focused() == name, 6.0), focused())


def line(text):
    """Types it as a person does, with Shift for a capital: a key by itself types the small letter."""
    for character in text:
        xinput.key(character, ("Shift",) if character.isupper() or character in SHIFTED else (), pause=0.02)


def only_lines(rows):
    """No three of the rows are next to each other."""
    return not any(row + 1 in rows and row + 2 in rows for row in rows)


def drawn_whole(what, buttons=False, ring=False):
    """What is on the screen is what a redraw of everything puts there: nothing cut off, nothing left behind (the platform's gap 31).

    Only the caret, which blinks, may differ: a box at most 2 px wide. A shade of a letter's soft edge that no eye sees is none either.

    With `buttons`, for the page of a connection without a field: the platform's gap 31 still leaves a line behind, 1 px or 2 high, of a button's ring or
    of what was scrolled, which is known and passed over here; and GTK takes a ring away by itself some seconds after the last key, which is waited for.
    With `ring`, for a question, only outside the question itself: that stands on whole pixels, and no point of it may be left. What is passed over is
    printed."""
    xinput.move(1, 1)
    time.sleep(6.5 if buttons or ring else 2.5)  # the scroll bar has faded away, and with it the ring
    shot = os.path.join(OUT, "drawn-" + what.replace(" ", "-") + ".png")
    xinput.capture(shot)
    width, _, before = xinput.pixels()
    xinput.expose()
    _, _, after = xinput.pixels()
    rows = [row for row in range(len(before)) if before[row] != after[row]]
    redrawn = shot.replace(".png", "-redrawn.png")
    xinput.capture(redrawn)
    points = [(x, row) for row in rows for x in range(width) if any(abs(before[row][x * 3 + c] - after[row][x * 3 + c]) > SHADE for c in range(3))]
    beside = [(x, row) for x, row in points if ring and (x < QUESTION_LEFT or row < QUESTION_TOP)]
    if beside and only_lines({row for _, row in beside}):
        print(f"passed over beside the question, {what}: {len(beside)} px in the rows {sorted({row for _, row in beside})}")
        points = [point for point in points if point not in set(beside)]
    if buttons:
        # The caret of a field that has the keyboard: beside a line that is passed over it would make one box of the two.
        columns = {x: sum(1 for point in points if point[0] == x) for x, _ in points}
        caret = {x for x, high in columns.items() if high >= 8}
        if len(caret) <= 2:
            points = [point for point in points if point[0] not in caret]
    if buttons and points and only_lines({row for _, row in points}):
        print(f"passed over, {what}: {len(points)} px in the rows {sorted({row for _, row in points})}")
        points = []
    box = (min(x for x, _ in points), points[0][1], max(x for x, _ in points), points[-1][1]) if points else None
    check(f"nothing is cut off or left behind: {what}", box is None or box[2] - box[0] < 2, f"{len(points)} px differ in {box}, see {shot}")


def seen(method, signals=SIGNALS):
    path = os.path.join(signals, "seen")
    if not os.path.exists(path):
        return 0
    with open(path) as handle:
        return sum(1 for row in handle if json.loads(row).get("method") == method)


def given_to_servers():
    """For each server process of this run: whether it was given the value."""
    given = []
    for process in filter(str.isdigit, os.listdir("/proc")):
        try:
            with open(f"/proc/{process}/cmdline", "rb") as command, open(f"/proc/{process}/environ", "rb") as environment:
                if command.read().startswith(b"/usr/bin/python3\0-I\0" + SERVER.encode() + b"\0" + SIGNALS.encode()):
                    given.append(f"NOTES_TOKEN={SECRET}".encode() in environment.read().split(b"\0"))
        except OSError:
            continue
    return given


def saved():
    with open(os.path.join(HOME, os.environ["SAFFRON_FOLDER"], "connections.yml")) as handle:
        return handle.read()


def agents_saved():
    """The file's `agents:` lines alone: a path in it can hold an agent's name."""
    return [row for row in saved().splitlines() if row.strip().startswith("agents:")]


def open_page():
    time.sleep(1.0)
    press("Settings", "Settings in the rail")
    press("Connections", "the Connections section")
    check("the page is open", wait_for(lambda: says("An agent gets only the ones you give it.")), names())


def add():
    press("Add connection", "Add connection")
    settles_on("Name of the connection", "focus goes to the name")
    line("notes")
    check("Tab reaches the command", tab_to("Command of the connection", 3), focused())
    line("/usr/bin/python3")
    check("Tab reaches the arguments", tab_to("Arguments of the connection, one on each line", 3), focused())
    for index, argument in enumerate(("-I", SERVER, SIGNALS, "odd")):
        if index:
            xinput.key("Return")
        line(argument)
    press("Add and start", "Add and start: Tab leaves the arguments", limit=3)
    check("it starts and says Running", wait_for(lambda: says("notes, Running")), names())
    check("focus is somewhere on the page, not lost", focused() is not None, focused())
    check("its tools are listed", wait_for(lambda: says("good: Off")), names())
    check("a new tool is on Ask me", wait_for(lambda: "good: Ask me, selected" in names()), [n for n in names() if "good" in n])
    check("the file holds it", "/usr/bin/python3" in saved())


def value():
    press("Add a value for notes", "Add a value")
    check("what a value can reach is said before it is entered", wait_for(lambda: says(REACH)), names())
    settles_on("Name of the variable for notes", "focus goes to the variable's name")
    drawn_whole("the entry opened")
    header, reach, cancel = (edges_of(name) for name in ("Connections", REACH, "Cancel entering a value for notes"))
    check("what a value can reach, Save and Cancel are all in view", None not in (header, reach, cancel) and 80 < reach[0] and cancel[1] <= xinput.height(),
          (header, reach, cancel, xinput.height()))
    check("Add a value is away while one is entered", "Add a value for notes" not in names(), names())
    xinput.capture(os.path.join(OUT, "entering.png"))
    press("Cancel entering a value for notes", "Cancel", limit=5)
    settles_on("Add a value for notes", "focus is back on Add a value, which is there again")
    xinput.key("Return")
    settles_on("Name of the variable for notes", "focus goes to the variable's name again")
    line("NOTES_TOKEN")
    drawn_whole("the name typed")
    check("Tab reaches the hidden value", tab_to("Value for notes, hidden", 3), focused())
    drawn_whole("on to the value")
    line("a")
    hidden = text_of("Value for notes, hidden")
    check("the field gives a screen reader a dot for what is typed, never the letter", hidden is not None and len(hidden) == 1 and hidden != "a", repr(hidden))
    xinput.key("BackSpace")
    line(SECRET)
    hidden = text_of("Value for notes, hidden")
    check("and as many dots as were typed", hidden is not None and len(hidden) == len(SECRET) and len(set(hidden)) == 1, repr(hidden))
    check("the name's field does give its text, so the look is a real one", text_of("Name of the variable for notes") == "NOTES_TOKEN", repr(text_of("Name of the variable for notes")))
    check("the value is not in the tree a screen reader reads", not says(SECRET))
    drawn_whole("the value typed")
    check("Shift and Tab go back to the name", tab_to("Name of the variable for notes", 3, back=True), focused())
    drawn_whole("back to the name")
    xinput.key("End")
    xinput.key("BackSpace")
    line("N")
    drawn_whole("the name changed")
    check("Tab reaches the hidden value again", tab_to("Value for notes, hidden", 3), focused())
    drawn_whole("on to the value again")
    xinput.key("End")
    xinput.key("BackSpace")
    line(SECRET[-1])
    drawn_whole("the value changed")
    xinput.capture(os.path.join(OUT, "value.png"))
    xinput.key("Return")
    check("Enter saves it: the row says where it is kept", wait_for(lambda: says("value kept in your system keychain")), names())
    check("focus is somewhere on the page, not lost", focused() is not None, focused())
    check("the value is not in the file", SECRET not in saved())
    check("the server that ran without it has ended", wait_for(lambda: "Start notes" in names() and not given_to_servers()), names())
    press("Start notes", "Start")
    check("it runs with the value", wait_for(lambda: says("notes, Running")) and given_to_servers() == [True], given_to_servers())


def tool():
    press("good: Allow", "the tool's Allow")
    check("what Allow means is said over the tools", wait_for(lambda: says(ALLOW_MEANS)), names())
    check("focus stays on the switch", wait_for(lambda: focused() == "good: Allow, selected", 4.0), focused())
    check("the file says allow", wait_for(lambda: "allow" in saved()), saved())


def agent():
    press("Give notes to an agent", "Add under the agents")
    check("the list says where agents come from", wait_for(lambda: says("BUILT IN")), names())
    for _ in range(12):
        if "reviewer" in (focused() or ""):
            break
        xinput.key("Down")
        time.sleep(0.15)
    check("the arrows reach the reviewer", "reviewer" in (focused() or ""), focused())
    xinput.key("Return")
    chip = "Take notes away from reviewer, Built in"
    check("the reviewer has it", wait_for(lambda: chip in names()), names())
    if says("Agents that can use it") and any(n.startswith("reviewer, current") for n in names()):
        xinput.key("Escape")
    check("focus is somewhere on the page, not lost", wait_for(lambda: focused() is not None, 4.0), focused())
    check("the file names the agent", wait_for(lambda: any("reviewer" in row for row in agents_saved())), saved())
    press(chip, "the reviewer's chip")
    check("pressing it takes the connection away", wait_for(lambda: chip not in names() and not any("reviewer" in row for row in agents_saved())), saved())
    check("focus is somewhere on the page, not lost", wait_for(lambda: focused() is not None, 4.0), focused())
    press("Give notes to an agent", "Add again")
    for _ in range(12):
        if "reviewer" in (focused() or ""):
            break
        xinput.key("Down")
        time.sleep(0.15)
    xinput.key("Return")
    check("the reviewer has it again", wait_for(lambda: chip in names()), names())
    xinput.key("Escape")


def restart():
    before = seen("initialize")
    press("Restart notes", "Restart")
    check("it was started again", wait_for(lambda: seen("initialize") > before), before)
    check("it says Running again", wait_for(lambda: says("notes, Running")), names())
    check("focus is still on Restart", wait_for(lambda: focused() in ("Restart notes", "Start notes"), 4.0), focused())


ARGUMENTS = "Arguments of notes, one on each line"


def cancel():
    """Changed arguments that are taken back: the app hung as one text of the field took the place of another (issue #84)."""
    before = text_of(ARGUMENTS)
    check("the arguments are there", before is not None and SERVER in before, before)
    check("Tab reaches the arguments", tab_to(ARGUMENTS), passed)
    line("more")
    check("they are changed", wait_for(lambda: text_of(ARGUMENTS) not in (before, None)), text_of(ARGUMENTS))
    press("Cancel changing the command of notes", "Cancel")
    check("the app still answers, with the old arguments", wait_for(lambda: text_of(ARGUMENTS) == before), text_of(ARGUMENTS))
    check("and nothing more to save", wait_for(lambda: "Save the command of notes" not in names()), names())


COMMAND, NEW_ARGUMENTS = "Command of the connection", "Arguments of the connection, one on each line"


def card(name):
    """What the offer about the setting `name` is called, which has the keyboard before its buttons do."""
    return f"{name}: Looks like a setting. Left as an argument, it is saved in your connections file as plain text. If it is a key, keep it in the keychain."


def key_does_not_come_back(field, what):
    """Undo and redo, as often as anything could be left of what was typed or pasted: GTK forgets it when the text is set from code."""
    for name, modifiers in (("z", ("Control",)), ("z", ("Control", "Shift")), ("y", ("Control",))):
        for _ in range(6):
            xinput.key(name, modifiers, pause=0.05)
            if SECRET in (text_of(field) or ""):
                break
        check(f"{'+'.join(modifiers)}+{name} doesn't bring the key back: {what}", SECRET not in (text_of(field) or "") and not says(SECRET), text_of(field))


def arguments_before_command():
    """The arguments first, looked at while there is no command, then docker: its option with a key in it is asked about all the same (the code review of issue #86)."""
    press("Add connection", "Add connection, for docker")
    settles_on("Name of the connection", "focus goes to the name")
    line("box")
    tab_to(NEW_ARGUMENTS, 14)
    for each in ("run", "NOTES_OTHER=1", f"-eNOTES_TOKEN={SECRET}", "img"):
        line(each)
        if each != "img":
            xinput.key("Return")
    press("Keep NOTES_OTHER in the keychain", "Keep, for what is recognised without a command")
    settles_on(NEW_ARGUMENTS, "focus goes back to the arguments")
    check("the option isn't one yet", SECRET in (text_of(NEW_ARGUMENTS) or ""), text_of(NEW_ARGUMENTS))
    tab_to(COMMAND, 14, back=True)
    line("docker")
    press("Add and start", "Add and start, with a key in docker's option")
    settles_on(card("NOTES_TOKEN"), "it is asked about, and focus goes there")
    check("the key is out of the field", SECRET not in (text_of(NEW_ARGUMENTS) or "") and not says(SECRET), text_of(NEW_ARGUMENTS))
    check("nothing is in the file", "docker" not in (saved() if os.path.exists(os.path.join(HOME, os.environ["SAFFRON_FOLDER"], "connections.yml")) else ""))
    press("Take out NOTES_TOKEN", "Take it out")
    check("docker's option goes too", wait_for(lambda: text_of(NEW_ARGUMENTS) == "run\nimg"), text_of(NEW_ARGUMENTS))
    press("Cancel adding a connection", "Cancel")
    check("the form is closed", wait_for(lambda: COMMAND not in names()), names())


def another_command():
    """A line that is emptied by hand keeps what was taken out of it to be answered; one that is pasted over takes it along."""
    press("Add connection", "Add connection, to change a line")
    settles_on("Name of the connection", "focus goes to the name")
    tab_to(COMMAND, 14)
    line(f"NOTES_TOKEN={SECRET} npx -y foo")
    tab_to(NEW_ARGUMENTS, 14)
    check("the setting is asked about", wait_for(lambda: "Keep NOTES_TOKEN in the keychain" in names()), names())
    tab_to(COMMAND, 14, back=True)
    xinput.key("End")
    for _ in "npx -y foo":
        xinput.key("BackSpace", pause=0.03)
    check("the command is empty", wait_for(lambda: text_of(COMMAND) == ""), text_of(COMMAND))
    line("uvx foo")
    tab_to(NEW_ARGUMENTS, 14)
    check("emptied by hand, the setting is asked about still", wait_for(lambda: says("This is a whole command line.")) and "Keep NOTES_TOKEN in the keychain" in names(), names())
    line("other -v")
    xinput.key("a", ("Control",))
    xinput.key("x", ("Control",))
    tab_to(COMMAND, 14, back=True)
    xinput.key("a", ("Control",))
    xinput.key("v", ("Control",))
    check("pasted over, it goes with the line", wait_for(lambda: text_of(COMMAND) == "other -v" and "Keep NOTES_TOKEN in the keychain" not in names()), (text_of(COMMAND), names()))
    press("Cancel adding a connection", "Cancel")
    check("the form is closed again", wait_for(lambda: COMMAND not in names()), names())


def scenario_form():
    """Issue #86: a whole command line and settings in the Add form, then a setting that is in the file already."""
    open_page()
    arguments_before_command()
    another_command()
    press("Add connection", "Add connection")
    settles_on("Name of the connection", "focus goes to the name")
    line("notes")
    tab_to(COMMAND, 14)
    line(f"NOTES_TOKEN={SECRET} /usr/bin/python3 -I {SERVER} '{SIGNALS}'")
    check("typing alone changes nothing", SECRET in (text_of(COMMAND) or ""), text_of(COMMAND))
    check("Tab reaches the arguments", tab_to(NEW_ARGUMENTS, 14), focused())
    check("the line is offered as its parts", wait_for(lambda: says("This is a whole command line.")), names())
    check("the key is out of the field and of all a screen reader reads", SECRET not in (text_of(COMMAND) or "") and not says(SECRET), text_of(COMMAND))
    check("the keyboard is where it was", focused() == NEW_ARGUMENTS, focused())
    tab_to(COMMAND, 14, back=True)
    key_does_not_come_back(COMMAND, "a line in Command")
    check("the line is still what it was", text_of(COMMAND) == f"/usr/bin/python3 -I {SERVER} '{SIGNALS}'", text_of(COMMAND))
    xinput.capture(os.path.join(OUT, "line.png"))
    press("Add and start", "Add and start, too early")
    check("it says to choose first", wait_for(lambda: says("Choose first what to do with each setting.")), names())
    in_front = "NOTES_TOKEN: Looks like a setting for the server. Keep it in the keychain, or take it out if the server doesn't need it."
    settles_on(in_front, "focus goes to the first setting, and to none of its answers")
    for key in ("Return", " "):
        xinput.key(key)
        time.sleep(0.3)
    check("a second press answers nothing", focused() == in_front and "Value of NOTES_TOKEN, hidden" not in names(), focused())
    xinput.capture(os.path.join(OUT, "card.png"))
    check("Tab goes on to its first answer", tab_to("Keep NOTES_TOKEN in the keychain", 1), focused())
    check("nothing is in the file", not os.path.exists(os.path.join(HOME, os.environ["SAFFRON_FOLDER"], "connections.yml")) or "python3" not in saved())
    xinput.key("Return")
    settles_on(COMMAND, "focus goes back to the command")
    hidden = text_of("Value of NOTES_TOKEN, hidden")
    check("the value's field gives dots only", hidden is not None and len(hidden) == len(SECRET) and len(set(hidden)) == 1, repr(hidden))
    drawn_whole("a setting kept")
    press("Split the command line into the command and its arguments", "Split it")
    settles_on(COMMAND, "focus is on the command after Split it")
    check("the parts are in their fields", (text_of(COMMAND), text_of(NEW_ARGUMENTS)) == ("/usr/bin/python3", f"-I\n{SERVER}\n{SIGNALS}"), (text_of(COMMAND), text_of(NEW_ARGUMENTS)))

    tab_to(NEW_ARGUMENTS, 14)
    xinput.key("End", ("Control",))
    xinput.key("Return")
    line("odd")
    xinput.key("Return")
    line(f"NOTES_OTHER={SECRET}")
    check("typed by hand it is in plain sight until the field is left", SECRET in (text_of(NEW_ARGUMENTS) or ""), text_of(NEW_ARGUMENTS))
    xinput.key("a", ("Control",))
    xinput.key("x", ("Control",))
    check("the arguments are cut", wait_for(lambda: text_of(NEW_ARGUMENTS) == ""), text_of(NEW_ARGUMENTS))
    xinput.key("v", ("Control",))
    check("a paste is recognised by itself", wait_for(lambda: "Keep NOTES_OTHER in the keychain" in names()), names())
    left = f"-I\n{SERVER}\n{SIGNALS}\nodd"
    check("the key is out of the field, and the keyboard still in it", wait_for(lambda: (text_of(NEW_ARGUMENTS) or "").rstrip("\n") == left) and focused() == NEW_ARGUMENTS, (text_of(NEW_ARGUMENTS), focused()))
    key_does_not_come_back(NEW_ARGUMENTS, "a paste in Arguments")
    xinput.capture(os.path.join(OUT, "setting.png"))
    press("Keep NOTES_OTHER in the keychain", "Keep for the second")
    settles_on(NEW_ARGUMENTS, "focus goes back to the arguments")
    press("Take out NOTES_OTHER", "Take it out")
    check("its row is gone", wait_for(lambda: "Value of NOTES_OTHER, hidden" not in names()), names())
    check("Tab reaches the arguments again", tab_to(NEW_ARGUMENTS), focused())
    xinput.key("End", ("Control",))
    xinput.key("Return")
    line(f"npx other NOTES_WHOLE={SECRET}")
    tab_to(COMMAND, 14, back=True)
    check("one further on in an argument is asked about, and says where a whole line goes", wait_for(lambda: says("Paste a whole command line into Command")) and "Keep NOTES_WHOLE in the keychain" not in names(), names())
    check("the whole argument is out of the field", SECRET not in (text_of(NEW_ARGUMENTS) or "") and not says(SECRET), text_of(NEW_ARGUMENTS))
    xinput.capture(os.path.join(OUT, "further.png"))
    press("Take out NOTES_WHOLE", "Take it out, further on")
    check("only that argument is gone", wait_for(lambda: (text_of(NEW_ARGUMENTS) or "").rstrip("\n") == left), text_of(NEW_ARGUMENTS))
    press("Add and start", "Add and start")
    check("it runs, with the value from its first start on", wait_for(lambda: says("notes, Running")) and given_to_servers() == [True] and seen("initialize") == 1, (given_to_servers(), seen("initialize")))
    check("focus is somewhere on the page, not lost", wait_for(lambda: focused() is not None, 4.0), focused())
    check("the file has the name and not the value", "NOTES_TOKEN" in saved() and SECRET not in saved(), "NOTES_TOKEN" in saved())

    check("Tab reaches the connection's arguments", tab_to(ARGUMENTS), passed)
    xinput.key("End", ("Control",))
    xinput.key("Return")
    line("NOTES_PLAIN=plainly")
    press("Leave NOTES_PLAIN as an argument", "Leave it as an argument, once the field is left")
    settles_on(ARGUMENTS, "focus goes back to the arguments of the connection")
    check("it stands where it was", (text_of(ARGUMENTS) or "").endswith("odd\nNOTES_PLAIN=plainly"), text_of(ARGUMENTS))
    press("Save the command of notes", "Save")
    check("the page names it", wait_for(lambda: "Move NOTES_PLAIN of notes to the keychain" in names()), names())
    check("the file has it as plain text", "NOTES_PLAIN=plainly" in saved())
    press("Use the kept values for notes", "Use the kept values") if "Use the kept values for notes" in names() else None
    press("Move NOTES_PLAIN of notes to the keychain", "Move it to the keychain")
    check("the page says what to do about the old value", wait_for(lambda: says("NOTES_PLAIN is in the keychain now. Replace the old one.")), names())
    check("the file has the name and not the value any more", wait_for(lambda: "plainly" not in saved() and "NOTES_PLAIN" in saved()))
    check("focus is somewhere on the page, not lost", wait_for(lambda: focused() is not None, 4.0), focused())
    xinput.capture(os.path.join(OUT, "moved.png"))
    press("Remove notes", "Remove")
    wait_for(lambda: says("Remove notes?"))
    press("Remove", "Remove in the dialog", limit=3)
    check("it is gone from the page", wait_for(lambda: says("No connections yet")), names())


def scenario_first():
    open_page()
    check("nothing is there yet", says("No connections yet"), names())
    add()
    cancel()
    value()
    tool()
    agent()
    restart()
    xinput.capture(os.path.join(OUT, "set.png"))


def scenario_second():
    open_page()
    check("the connection is listed after a relaunch", wait_for(lambda: any(n.startswith("notes, ") for n in names())), names())
    check("the tool is still on Allow", "allow" in saved())
    press("Remove notes", "Remove")
    check("it asks first", wait_for(lambda: says("Remove notes?")), names())
    settles_on("Cancel", "focus rests on Cancel")
    xinput.key("Escape")
    check("Escape keeps it", wait_for(lambda: not says("Remove notes?")) and "notes" in saved())
    settles_on("Remove notes", "focus is back on Remove")
    xinput.key("Return")
    wait_for(lambda: says("Remove notes?"))
    press("Remove", "Remove in the dialog", limit=3)
    check("it is gone from the page", wait_for(lambda: says("No connections yet")), names())
    check("it is gone from the file", "python3" not in saved(), saved())
    check("focus is somewhere on the page, not lost", wait_for(lambda: focused() is not None, 4.0), focused())


FILE = "Connections file of the project orchard"
FILE_ROW = "Connections file of the project orchard, "
THEIRS = "notes, from the project orchard"
SHOW_NOW = f"Show what it says now: {FILE}"
PROJECT_REACH = "What you accept runs as you. It can reach your files, your SSH keys and your Claude login and, while your keychain is unlocked, your Claude and GitHub tokens and the keys of your other connections. It can also change your connections file and Saffron's records. Saffron can't tell whether it is safe, or notice if the program itself changes. What its tools say can also steer an agent, for example into using your other connections."


def write_project(*words):
    """The project's file, put in place whole, as an editor or git does."""
    folder = os.path.join(PROJECT, ".saffron")
    os.makedirs(folder, exist_ok=True)
    arguments = json.dumps(["-I", SERVER, PROJECT_SIGNALS, *words])
    with open(os.path.join(folder, "new"), "w") as handle:
        handle.write(f"connections:\n  notes:\n    command: /usr/bin/python3\n    args: {arguments}\n")
    os.replace(os.path.join(folder, "new"), os.path.join(folder, "connections.yml"))


def project_servers():
    """The project's server's processes, and whether it ever got a message: it writes that down itself."""
    running = []
    for process in filter(str.isdigit, os.listdir("/proc")):
        try:
            with open(f"/proc/{process}/cmdline", "rb") as command:
                if command.read().startswith(b"/usr/bin/python3\0-I\0" + SERVER.encode() + b"\0" + PROJECT_SIGNALS.encode()):
                    running.append(process)
        except OSError:
            continue
    return running, os.path.exists(os.path.join(PROJECT_SIGNALS, "seen"))


def in_view(*named):
    edges = [edges_of(name) for name in named]
    return None not in edges and all(edge[0] >= 80 and edge[1] <= xinput.height() for edge in edges), edges


def scrolled_whole(what):
    """The question from its beginning to its end, a notch of the wheel at a time: each step is what a redraw of everything draws."""
    _, _, last = xinput.pixels()
    for step in range(1, 40):
        xinput.move(700, xinput.height() - 60)
        xinput.scroll(1)
        time.sleep(0.5)
        xinput.move(1, 1)
        time.sleep(0.5)
        drawn_whole(f"{what} scrolled {step}", ring=step == 1)
        _, _, now = xinput.pixels()
        if now == last:
            return check(f"{what} was scrolled to its end", in_view(f"Accept the {FILE}")[0], in_view(f"Accept the {FILE}"))
        last = now
    check(f"{what} was scrolled to its end", False)


def clicks_as_it_changes(*words, goes=False):
    """With the pointer on Accept, which was in view, the file becomes another while the user clicks: nobody has read what it says now.

    With `goes` it is deleted first, and written anew once the page says so."""
    accept = box_of(f"Accept the {FILE}")
    x, y = accept.x + accept.width // 2, accept.y + accept.height // 2
    xinput.move(x, y)
    if goes:
        os.remove(os.path.join(PROJECT, ".saffron", "connections.yml"))
        check("the file goes: it is said, and nothing can be accepted", wait_for(lambda: says("The file isn't there any more")) and f"Accept the {FILE}" not in names(), names())
        xinput.click(x, y)
    write_project(*words)
    for _ in range(25):
        xinput.click(x, y)
        time.sleep(0.04)
    what = f"clicks on Accept as the file becomes {words[-1]}"
    check(f"{what}: what it says now is to be asked for", wait_for(lambda: SHOW_NOW in names()), names())
    xinput.click(x, y)
    time.sleep(0.5)
    check(f"{what}: it isn't accepted", any(name.startswith(FILE_ROW + "Needs your answer") for name in names()) and SHOW_NOW in names(), names())
    button = box_of(SHOW_NOW)
    check(f"{what}: the button is elsewhere", button.y + button.height < y - 20 or button.y > y + 20, (button.y, button.height, y))


def scenario_project():
    write_project("odd")
    time.sleep(1.0)
    xinput.key("o", ("Control",))
    check("the project is added", wait_for(lambda: "orchard" in names()), names())
    open_page()
    check("its file's question is open", wait_for(lambda: FILE_ROW + "Needs your answer, selected" in names()), names())
    check("where it came from is said", says("This file came with the project orchard, or an agent wrote it there."), names())
    check("each argument is there whole", all(text in names() for text in ("/usr/bin/python3", "-I", SERVER, PROJECT_SIGNALS, "odd")), names())
    check("that it can't be told what it runs is said", says("Saffron can't tell what this program runs"), names())
    check("what it can reach is said", PROJECT_REACH in names(), names())
    check("that no commit is known is said", wait_for(lambda: says("Saffron can't tell whether the project's last commit has this content.")), names())
    check("focus isn't on Accept", focused() != f"Accept the {FILE}", focused())
    xinput.capture(os.path.join(OUT, "question.png"))
    drawn_whole("the question", ring=True)
    scrolled_whole("the question")
    check("Tab reaches Not now", tab_to(f"Not now: {FILE}"), passed)
    check("and before it nothing of Accept", f"Accept the {FILE}" not in passed, passed)
    check("both answers are in view then", wait_for(lambda: in_view(f"Not now: {FILE}", f"Accept the {FILE}")[0], 4.0), in_view(f"Not now: {FILE}", f"Accept the {FILE}"))
    drawn_whole("the answers", ring=True)
    for _ in range(6):
        xinput.key("Prior")
    check("Page Up shows its beginning again, from Not now", wait_for(lambda: in_view(FILE)[0], 4.0), in_view(FILE))
    check("focus is still on Not now", focused() == f"Not now: {FILE}", focused())
    xinput.key("Return")
    settles_on(FILE_ROW + "Needs your answer", "Not now goes back to the file's row")
    check("nothing was started", project_servers() == ([], False), project_servers())
    xinput.key("Return")
    check("Enter on the row opens the question again", wait_for(lambda: PROJECT_REACH in names()), names())
    press(f"Accept the {FILE}", "Accept")
    check("its connection is listed, and doesn't run", wait_for(lambda: THEIRS + ", Not running, selected" in names()), names())
    settles_on(FILE_ROW + "In use", "focus goes to the file's row")
    check("the project's name is under the connection's", "From the project orchard" in names(), names())
    check("accepting started nothing", project_servers() == ([], False), project_servers())
    xinput.capture(os.path.join(OUT, "accepted.png"))
    drawn_whole("accepted", buttons=True)
    press(f"Start {THEIRS}", "Start")
    check("it runs", wait_for(lambda: THEIRS + ", Running, selected" in names()), names())
    check("it was started once", seen("initialize", PROJECT_SIGNALS) == 1 and len(project_servers()[0]) == 1, project_servers())
    check("nothing on the page changes its command", not any(name.startswith(("Command of notes", "Remove notes", "Add a value")) for name in names()), names())

    write_project("odd", "--more")
    check("the file changes: the server ends", wait_for(lambda: not project_servers()[0]), project_servers())
    check("and the question is back", wait_for(lambda: any(name.startswith(FILE_ROW + "Needs your answer") for name in names())), names())
    settles_on(FILE_ROW + "Needs your answer, selected. It changed since you accepted it.", "focus goes from what is gone to the file's row")
    check("it came by itself: there is no Accept yet, and why is said", SHOW_NOW in names() and says("This is new since you last looked.") and f"Accept the {FILE}" not in names(), names())
    drawn_whole("a question that came by itself", ring=True)
    press(SHOW_NOW, "Show what it says now")
    check("with what is new in it", wait_for(lambda: "--more" in names() and "new" in names() and "Before, as you accepted it" in names()), names())
    settles_on(FILE_ROW + "Needs your answer, selected. It changed since you accepted it.", "focus goes to the file's row, where Enter answers nothing")
    xinput.capture(os.path.join(OUT, "changed.png"))
    drawn_whole("the changed question", ring=True)
    scrolled_whole("the changed question")
    check("Tab reaches Accept", tab_to(f"Accept the {FILE}"), passed)
    write_project("odd", "--other")
    settles_on(SHOW_NOW, "the file changes under it: the keyboard goes from Accept to Show what it says now")
    check("that it changed is said, and nothing can be accepted", says("This is new since you last looked.") and f"Accept the {FILE}" not in names(), names())
    xinput.capture(os.path.join(OUT, "withheld.png"))
    drawn_whole("Accept withheld", ring=True)
    xinput.key("Return")
    check("it is drawn anew", wait_for(lambda: "--other" in names() and "--more" not in names()), names())
    tab_to(f"Accept the {FILE}")
    wait_for(lambda: in_view(f"Accept the {FILE}")[0], 4.0)
    clicks_as_it_changes("odd", "--third")
    write_project("odd", "--fourth")
    time.sleep(1.0)
    check("one more change withholds it still", SHOW_NOW in names() and f"Accept the {FILE}" not in names(), names())
    press(SHOW_NOW, "Show what it says now again")
    check("the last content is drawn", wait_for(lambda: "--fourth" in names() and "--third" not in names()), names())
    tab_to(f"Accept the {FILE}")
    wait_for(lambda: in_view(f"Accept the {FILE}")[0], 4.0)
    clicks_as_it_changes("odd", "--fifth")
    press(SHOW_NOW, "Show what it says now once more")
    wait_for(lambda: "--fifth" in names())
    tab_to(f"Accept the {FILE}")
    wait_for(lambda: in_view(f"Accept the {FILE}")[0], 4.0)
    clicks_as_it_changes("odd", "--sixth", goes=True)
    write_project("odd", "--seventh")
    check("a second change in a row says so anew", wait_for(lambda: says("This has changed 2 times since you last looked.")), names())
    press(SHOW_NOW, "Show what it says now after the file went")
    wait_for(lambda: "--seventh" in names())
    check("nothing was started again", seen("initialize", PROJECT_SIGNALS) == 1, seen("initialize", PROJECT_SIGNALS))
    press(f"Accept the {FILE}", "Accept again")
    check("it is listed again", wait_for(lambda: any(name.startswith(THEIRS + ", ") for name in names())), names())
    settles_on(FILE_ROW + "In use", "focus goes to the file's row again")
    xinput.key("Return")
    press(f"Stop using this file: {FILE}", "Stop using this file")
    check("it asks", wait_for(lambda: says("Stop using this file?")), names())
    settles_on("Cancel", "focus rests on Cancel")
    xinput.capture(os.path.join(OUT, "stop.png"))
    xinput.key("Escape")
    check("Escape keeps it", wait_for(lambda: not says("Stop using this file?")) and FILE_ROW + "In use, selected" in names(), names())
    xinput.key("Return")
    wait_for(lambda: says("Stop using this file?"))
    press("Stop using this file", "Stop using in the dialog", limit=4)
    check("the file waits for an answer again", wait_for(lambda: FILE_ROW + "Needs your answer, selected" in names()), names())
    check("and its connection is gone", not any(name.startswith(THEIRS) for name in names()), names())
    check("focus is somewhere on the page, not lost", wait_for(lambda: focused() is not None, 4.0), focused())
    check("nothing runs", project_servers()[0] == [] and seen("initialize", PROJECT_SIGNALS) == 1, project_servers())


ADDRESS = "Address of the connection"


class WebServer:
    """What web_server.py, which check-connections.sh started, says of itself."""

    def __init__(self):
        port = os.path.join(SIGNALS, "port")
        if not wait_for(lambda: os.path.exists(port)):
            sys.exit("drive_connections: the web server did not start")
        with open(port) as handle:
            self.port = handle.read()

    def seen(self):
        with open(os.path.join(SIGNALS, "web")) as handle:
            return [json.loads(row) for row in handle]

    def asked(self, method):
        return sum(1 for row in self.seen() if row.get("method") == method)


def scenario_web():
    server = WebServer()
    plain = f"http://127.0.0.1:{server.port}/mcp"
    open_page()
    press("Add connection", "Add connection")
    settles_on("Name of the connection", "focus goes to the name")
    line("site")
    tab_to("http, a server on the web", 3, back=True)
    xinput.key("Return")
    check("http is chosen", wait_for(lambda: "http, a server on the web, selected" in names()), names())
    settles_on("http, a server on the web, selected", "focus stays on it")
    check("Tab reaches the address", tab_to(ADDRESS, 4), focused())
    drawn_whole("the form of a web server", buttons=True)
    line("http://example.com/mcp")
    xinput.key("Tab")
    check("http to another computer is refused once the field is left", wait_for(lambda: any("http://" in name and "this computer" in name for name in names())), names())
    xinput.capture(os.path.join(OUT, "refused.png"))
    check("Shift+Tab goes back to the address", tab_to(ADDRESS, 3, back=True), focused())
    xinput.key("a", ("Control",))
    line(plain)
    check("over http it says that no key is sent", wait_for(lambda: says("A connection over http is sent no key.")), names())
    check("and offers none", "Add a key for the server" not in names(), names())
    check("nothing was asked yet", server.seen() == [], server.seen())
    press("Add and connect", "Add and connect", limit=6)
    check("it is connected", wait_for(lambda: says("site, Connected")), names())
    check("its tools are listed, on Ask me", wait_for(lambda: "search: Ask me, selected" in names()), names())
    check("focus is somewhere on the page, not lost", wait_for(lambda: focused() is not None, 4.0), focused())
    check("the file holds the address", plain in saved(), saved())
    drawn_whole("the page of a web server", buttons=True)
    xinput.capture(os.path.join(OUT, "connected.png"))
    before = server.asked("initialize")
    press("Reconnect site", "Reconnect")
    check("it is connected again", wait_for(lambda: server.asked("initialize") > before and says("site, Connected")), (before, names()))

    # A key goes over https alone. This server speaks none, so the handshake fails, and the key must not be among what came.
    press("Add connection", "Add connection again")
    settles_on("Name of the connection", "focus goes to the name again")
    line("keyed")
    tab_to("http, a server on the web", 3, back=True)
    xinput.key("Return")
    tab_to(ADDRESS, 4)
    line(plain.replace("http:", "https:"))
    check("a key can be added for https", wait_for(lambda: "Add a key for the server" in names()), names())
    press("Add a key for the server", "Add a key", limit=8)
    settles_on("Header, key 2", "focus goes to the header's name")
    press("Take out key 2", "Take it out", limit=60)
    header = "Header, key 1"
    check("the second key is gone", wait_for(lambda: "Header, key 2" not in names()), names())
    check("the keyboard is at the first", wait_for(lambda: (focused() or "").lower().endswith(("key 1", "key 1, hidden"))), focused())
    tab_to(header, back=True)
    xinput.key("a", ("Control",))
    line("X-Notes-Key")
    check("Tab reaches the key", tab_to("Key 1, hidden", 3), focused())
    line(SECRET)
    hidden = text_of("Key 1, hidden")
    check("the key's field gives dots only", hidden is not None and len(hidden) == len(SECRET) and len(set(hidden)) == 1, repr(hidden))
    drawn_whole("a key typed", buttons=True)
    xinput.capture(os.path.join(OUT, "key.png"))
    asked = len(server.seen())
    press("Add and connect", "Add and connect", limit=8)
    check("it can't be reached, and says so", wait_for(lambda: any(name.startswith("keyed, ") and "Connect" not in name for name in names())), names())
    check("its key is kept in the keychain", wait_for(lambda: says("key kept in your system keychain")), names())
    check("the file has the header and not the key", "X-Notes-Key" in saved() and SECRET not in saved())
    check("nothing of the key came to the server", SECRET not in json.dumps(server.seen()), len(server.seen()) - asked)
    check("the key is in nothing a screen reader reads", not says(SECRET))
    xinput.capture(os.path.join(OUT, "keyed.png"))
    # A key is for the address beside its field: when the user changes that meanwhile, the field closes and nothing of it is kept.
    press("Replace the key in X-Notes-Key for keyed", "Replace key")
    field = "Key in X-Notes-Key for keyed, hidden"
    settles_on(field, "focus goes to the key's field")
    line("another")
    check("Shift and Tab reach the address from there", tab_to("Address of keyed", back=True), passed)
    xinput.key("End")
    line("/other")
    press("Save the address of keyed", "Save", limit=4)
    check("the key's field closes with the new address, and that is said", wait_for(lambda: "/other" in saved() and says("so the key you were entering wasn't saved") and field not in names()), names())
    check("focus is still on the page", wait_for(lambda: focused() is not None, 4.0), focused())
    drawn_whole("a key's field closed by another address", buttons=True)
    press("Remove keyed", "Remove")
    check("it asks first, and says the key goes", wait_for(lambda: says("its keys are deleted from your keychain")), names())
    press("Remove", "Remove in the dialog", limit=3)
    check("it is gone", wait_for(lambda: not any(name.startswith("keyed, ") for name in names())), names())

    tab_to(next((name for name in names() if name.startswith("site, ")), "site"))
    xinput.key("Return")
    check("Tab reaches its address", tab_to("Address of site"), passed)
    asked = server.asked("initialize")
    xinput.key("End")
    line("/other")
    drawn_whole("another address typed", buttons=True)
    press("Save the address of site", "Save", limit=4)
    check("it is saved", wait_for(lambda: plain + "/other" in saved()), saved())
    check("focus is somewhere on the page, not lost", wait_for(lambda: focused() is not None, 4.0), focused())
    press("Remove site", "Remove")
    press("Remove", "Remove in the dialog", limit=3)
    check("it is gone from the page and the file", wait_for(lambda: not any(name.startswith("site, ") for name in names()) and plain not in saved()), names())


def scenario_import():
    config = {"mcpServers": {
        "notes": {"command": "/usr/bin/python3", "args": ["-I", SERVER, SIGNALS, "odd"], "env": {"NOTES_TOKEN": SECRET}},
        "Site": {"url": "https://example.invalid/mcp", "headers": {"X-Notes-Key": SECRET}},
        "store": {"command": "store-server", "args": [f"STORE_KEY={SECRET}"]},
        "tasks": {"command": "npx", "args": ["-y", "tasks-server@1.0.0"], "env": {"TASKS_HOME": "${HOME}"}}}}
    path = os.environ["SAFFRON_LIVE_PICK_FILE"]

    # Long commands: a button that showed more goes, and the keyboard goes on in the server it was for, not to the window's first control.
    words = {f"long-{at}": {"command": "/usr/bin/true", "args": [f"word{word}" for word in range(75 if at == 0 else 58)]} for at in range(10)}
    words["long-1"] = {"command": "/usr/bin/true", "type": "sse", "url": "https://example.invalid/sse"}
    with open(path, "w") as handle:
        json.dump({"mcpServers": words}, handle)
    open_page()
    press("Import a config", "Import a config")
    check("the long list is there", wait_for(lambda: "Show the rest: long-0" in names()), names())
    press("Show the rest: long-0", "Show the rest")
    settles_on("Add long-0, off", "the keyboard is on the tick of the server whose rest was shown")
    more = next((name for name in names() if name.startswith("Show ") and "more" in name), "")
    last = "Add long-9, off"
    check("a server is left to be shown", more != "" and last not in names(), names())
    press(more, "Show more servers")
    # Its name, as it can't be ticked before all its lines are drawn.
    settles_on("Name in Saffron: long-9", "the keyboard is in the first server that was new")
    xinput.key("Escape")
    check("Escape closes the long list", wait_for(lambda: last not in names()), names())

    with open(path, "w") as handle:
        json.dump(config, handle)
    began = seen("initialize")
    press("Import a config", "Import a config")
    check("the list is there", wait_for(lambda: "Add notes, off" in names()), names())
    xinput.key("Escape")
    check("Escape closes it", wait_for(lambda: "Add notes, off" not in names() and focused() == "Import a config"), focused())
    xinput.key("Return")
    check("and it opens again", wait_for(lambda: "Add tasks, off" in names()), names())
    check("focus goes to its beginning", wait_for(lambda: (focused() or "").startswith("Import from mcp.json")), focused())
    xinput.key("Return")
    time.sleep(0.3)
    check("Enter once more chooses nothing", not any(name.startswith("Add ") and name.endswith(", on") for name in names()), names())
    check("no value and no key is in what a screen reader reads", not says(SECRET), "")
    check("what is fetched, and that it can change, are said", says("tasks-server@1.0.0") and says("doesn't mean that it is safe"), names())
    check("each argument is there whole", all(text in names() for text in ("/usr/bin/python3", "-I", SERVER, SIGNALS, "odd")), names())
    xinput.capture(os.path.join(OUT, "list.png"))
    drawn_whole("the list", ring=True)
    press("Add notes, off", "the tick of the first")
    settles_on("Add notes, on", "focus stays on it")
    press("Show what is hidden in STORE_KEY of store", "Show")
    check("it is shown when asked", wait_for(lambda: says(SECRET)), "")
    settles_on("Hide what is shown in STORE_KEY of store", "focus stays on it")
    xinput.capture(os.path.join(OUT, "shown.png"))
    xinput.key("Return")
    check("and hidden again", wait_for(lambda: not says(SECRET)), "")
    press("Keep it in the keychain: STORE_KEY of store, off", "keep it in the keychain")
    settles_on("Keep it in the keychain: STORE_KEY of store, on", "focus stays on it")
    press("Add store, off", "the tick of the second")
    settles_on("Add store, on", "focus stays on it")
    press("Add tasks, off", "the tick of the last")
    settles_on("Add tasks, on", "focus stays on it")
    xinput.capture(os.path.join(OUT, "chosen.png"))
    drawn_whole("three chosen", ring=True)
    add_text = next((name for name in names() if name.startswith("Add 3")), "Add 3 connections")
    press(add_text, "Add", limit=12)
    settles_on("Import a config", "focus is back on Import a config")
    check("what is still to be entered is said, and stays", wait_for(lambda: says("3 connections were added.") and says("tasks (TASKS_HOME)")), names())
    check("they are listed", wait_for(lambda: any(name.startswith("notes, ") for name in names()) and any(name.startswith("store, ") for name in names())), names())
    check("the file has the names and no value", "NOTES_TOKEN" in saved() and "STORE_KEY" in saved() and SECRET not in saved(), saved())
    check("nothing was started", seen("initialize") == began, seen("initialize"))
    with open(path) as handle:
        check("the imported file is as it was", json.load(handle) == config)
    os.remove(path)
    xinput.capture(os.path.join(OUT, "added.png"))
    tab_to(next((name for name in names() if name.startswith("notes, ")), "notes"), back=True)
    xinput.key("Return")
    press("Start notes", "Start")
    check("it runs with the value from the file", wait_for(lambda: says("notes, Running")) and given_to_servers() == [True], given_to_servers())


def scenario_sign_in():
    sign_in, cancel, field = "Sign in: docs", "Cancel signing in to docs", "Client id of docs at accounts.example.com"
    check("the list says that a sign-in is needed", wait_for(lambda: says("docs, Sign in needed")), names())
    check("both being contacted is said before the press", says("so both are contacted"), names())
    press(sign_in, "Sign in")
    check("the dialog says who gets the access", wait_for(lambda: says("docs.example.com will be able to act as you at accounts.example.com")), names())
    settles_on("Cancel", "Cancel has the keyboard")
    check("what is asked for is in it", says("docs.read") and says("docs.write"), names())
    drawn_whole("the sign-in dialog", buttons=True)
    xinput.key("Escape")
    check("Escape ends the sign-in", wait_for(lambda: says("docs, Sign in needed") and not says("will be able to act as you")), names())
    settles_on(sign_in, "focus is back on Sign in")

    time.sleep(0.6)  # longer than the page refuses a press after its buttons changed
    xinput.key("Return")
    settles_on("Cancel", "it asks again")
    time.sleep(0.6)  # longer than the dialog refuses a press that was on its way
    press("Use my own client id", "the client id", limit=3)
    settles_on(field, "the field has the keyboard")
    shown, edges = in_view(field)
    check("the field is in view", shown, edges)
    xinput.capture(os.path.join(OUT, "client-id.png"))
    line("made-up-id")
    drawn_whole("the client id", buttons=True)
    xinput.key("Return")
    check("the dialog is back and says that the id is used", wait_for(lambda: says("The client id you entered is used.")), names())
    time.sleep(0.6)
    press("Open in browser", "Open in browser", limit=3)
    check("the list says that the browser is waited for", wait_for(lambda: says("docs, Waiting for your browser")), names())
    settles_on(cancel, "Cancel of the sign-in has the keyboard")
    drawn_whole("waiting for the browser", buttons=True)

    other = next((name for name in names() if name.startswith("squirrel-notes, ")), "squirrel-notes")
    tab_to(other, back=True)
    xinput.key("Return")
    check("another connection can be looked at meanwhile", wait_for(lambda: cancel not in names()) and says("docs, Waiting for your browser"), names())
    docs = next((name for name in names() if name.startswith("docs, ")), "docs")
    tab_to(docs, back=True)
    xinput.key("Return")
    check("and it still waits", wait_for(lambda: cancel in names()), names())
    press(cancel, "Cancel")
    check("it is cancelled", wait_for(lambda: says("docs, Sign in needed")), names())
    settles_on(sign_in, "focus goes to Sign in")
    xinput.capture(os.path.join(OUT, "cancelled.png"))


def both_at(one, other):
    """A place in the window that is in both of the boxes; None when they have none."""
    left, top = max(one.x, other.x), max(one.y, other.y)
    right, bottom = min(one.x + one.width, other.x + other.width), min(one.y + one.height, other.y + other.height)
    return ((left + right) // 2, (top + bottom) // 2) if right > left and bottom > top else None


def twice(at):
    """As a person double-clicks who is not fast: the window has shown what the first click did before the second comes."""
    xinput.click(*at, pause=0.2)
    xinput.click(*at)


def scenario_sign_in_twice():
    sign_in, cancel = "Sign in: docs", "Cancel signing in to docs"
    wait_for(lambda: sign_in in names())
    first = box_of(sign_in)
    press(sign_in, "Sign in")
    check("the server is asked", wait_for(lambda: cancel in names()), names())
    second = box_of(cancel)
    settles_on(cancel, "Cancel has the keyboard")
    time.sleep(0.6)
    xinput.key("Return")
    check("a key cancels", wait_for(lambda: sign_in in names()), names())
    at = both_at(first, second)
    if os.environ.get("SCREEN_W") == "1440":
        check("Cancel comes where Sign in was", at is not None, (first.y, second.y))

    # In the small window the sentences wrap to more lines and the two buttons don't meet: then the second click must do nothing for want of a button.
    from_sign_in = at or (first.x + first.width // 2, first.y + first.height // 2)
    from_cancel = at or (second.x + second.width // 2, second.y + second.height // 2)
    time.sleep(0.6)  # longer than the page refuses a press after its buttons changed
    twice(from_sign_in)
    check("a double click on Sign in begins one", wait_for(lambda: cancel in names()), names())
    time.sleep(0.6)
    check("and doesn't cancel it", cancel in names() and sign_in not in names(), names())
    twice(from_cancel)
    check("a double click on Cancel ends it", wait_for(lambda: sign_in in names()), names())
    time.sleep(0.6)
    check("and doesn't begin another", sign_in in names() and cancel not in names(), names())
    xinput.capture(os.path.join(OUT, "twice.png"))


def scenario_sign_out():
    check("it says where the user is signed in", wait_for(lambda: says("You are signed in to accounts.example.com since")), names())
    check("and what to do when the page never said it was done", says("If the page you signed in on never said that it was done, sign out."), names())
    tab_to("Sign out of docs")
    box = box_of("Sign out of docs")
    twice((box.x + box.width // 2, box.y + box.height // 2))
    check("the sign-in is gone", wait_for(lambda: "Sign in: docs" in names() and not says("You are signed in to")), names())
    settles_on("Sign in: docs", "focus goes to Sign in")
    time.sleep(0.6)
    check("and a double click begins no sign-in", not says("will be able to act as you"), names())
    drawn_whole("signed out", buttons=True)


Atspi.init()
tree = []
try:
    {"form": scenario_form, "first": scenario_first, "second": scenario_second, "project": scenario_project, "web": scenario_web, "import": scenario_import,
     "sign-in": scenario_sign_in, "sign-in-twice": scenario_sign_in_twice, "sign-out": scenario_sign_out}[SCENARIO]()
finally:
    tree = [entry for entry in entries() if entry["name"]]
    with open(os.path.join(OUT, "drive.json"), "w") as handle:
        json.dump({"scenario": SCENARIO, "checks": checks, "tree": tree}, handle, indent=1)
failed = [entry for entry in checks if not entry["ok"]]
print(f"{len(checks) - len(failed)} of {len(checks)} checks passed")
sys.exit(1 if failed else 0)
