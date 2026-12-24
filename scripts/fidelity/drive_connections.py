#!/usr/bin/env python3
"""Drives Settings, Connections from the keyboard on the real engine and a real MCP server (feature 0040, streams B and C).

Run by check-connections.sh, never directly. No key or click but the keyboard's is sent. Scenarios, on one data folder:
  first    open Settings and Connections, add the test server, see its tools, enter a value it is started again with (what is drawn is compared
           with a redraw of everything at each step), put a tool on Allow
           and read what that means, give it to an agent and take it back again, restart it, and leave it there
  second   after a relaunch: what was set is there, the value is not asked for; then remove it, Cancel first
  project  a project whose file lists a server: nothing starts before Accept, nor by it; Start does; the file changes, the server ends and the
           question is back, with what changed; it is accepted again, and Stop using this file asks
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
ALLOW_MEANS = "Allow: agents that have this connection use the tool without asking you."
REACH = "Saffron keeps it in your keychain and gives it only to this server, which can pass it on. If the server repeats it in an answer, it is kept in the thread and sent to your model's provider, such as Anthropic. Other programs of yours, such as your other servers, can normally read it while the server runs or your keychain is unlocked."
PROJECT, PROJECT_SIGNALS = os.environ["PROJECT"], os.environ["PROJECT_SIGNALS"]
SHIFTED = '_:~"{}|<>?!@#$%^&*()+'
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
    desktop = Atspi.get_desktop(0)
    for index in range(desktop.get_child_count()):
        child = desktop.get_child_at_index(index)
        for node in walk(child) if child is not None and "affron" in (child.get_name() or "") else ():
            try:
                if node.get_name() == name:
                    box = Atspi.Component.get_extents(node, Atspi.CoordType.WINDOW)
                    return box.y, box.y + box.height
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


def drawn_whole(what, buttons=False):
    """What is on the screen is what a redraw of everything puts there: nothing cut off, nothing left behind (the platform's gap 31).

    Only the caret, which blinks, may differ: a box at most 2 px wide. A shade of a letter's soft edge that no eye sees is none either.

    With `buttons`, for a page of buttons without a field: the platform's gap 31 still leaves a line behind, 1 px or 2 high, of a button's ring or of
    what was scrolled, which is known and passed over here; and GTK takes a ring away by itself some seconds after the last key, which is waited for."""
    xinput.move(1, 1)
    time.sleep(6.5 if buttons else 2.5)  # the scroll bar has faded away, and with it the ring
    shot = os.path.join(OUT, "drawn-" + what.replace(" ", "-") + ".png")
    xinput.capture(shot)
    width, _, before = xinput.pixels()
    xinput.expose()
    _, _, after = xinput.pixels()
    rows = [row for row in range(len(before)) if before[row] != after[row]]
    redrawn = shot.replace(".png", "-redrawn.png")
    xinput.capture(redrawn)
    points = [(x, row) for row in rows for x in range(width) if any(abs(before[row][x * 3 + c] - after[row][x * 3 + c]) > SHADE for c in range(3))]
    box = (min(x for x, _ in points), points[0][1], max(x for x, _ in points), points[-1][1]) if points else None
    check(f"nothing is cut off or left behind: {what}", box is None or box[2] - box[0] < 2 or (buttons and only_lines({row for _, row in points})), f"{len(points)} px differ in {box}, see {shot}")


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
    check("what Allow means is said", wait_for(lambda: says(ALLOW_MEANS)), names())
    check("focus stays on the switch", wait_for(lambda: focused() == "good: Allow, selected", 4.0), focused())
    check("the file says allow", wait_for(lambda: "allow" in saved()), saved())


def agent():
    press("Give notes to an agent", "Add under the agents")
    check("the list says where agents come from", wait_for(lambda: says("Ships with Saffron")), names())
    for _ in range(12):
        if "reviewer" in (focused() or ""):
            break
        xinput.key("Down")
        time.sleep(0.15)
    check("the arrows reach the reviewer", "reviewer" in (focused() or ""), focused())
    xinput.key("Return")
    chip = "Take notes away from reviewer, Ships with Saffron"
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


def scenario_first():
    open_page()
    check("nothing is there yet", says("No connections yet"), names())
    add()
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
PROJECT_REACH = "What you accept runs as you. It can reach your files, your SSH keys and your logins and, while your keychain is unlocked, the keys of your other connections. Saffron can't tell whether it is safe."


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
    drawn_whole("the question", buttons=True)
    check("Tab reaches Not now", tab_to(f"Not now: {FILE}"), passed)
    check("and before it nothing of Accept", f"Accept the {FILE}" not in passed, passed)
    check("both answers are in view then", wait_for(lambda: in_view(f"Not now: {FILE}", f"Accept the {FILE}")[0], 4.0), in_view(f"Not now: {FILE}", f"Accept the {FILE}"))
    drawn_whole("the answers", buttons=True)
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
    check("with what is new in it", wait_for(lambda: "--more" in names() and "new" in names() and "Before, as you accepted it" in names()), names())
    settles_on(FILE_ROW + "Needs your answer, selected. It changed since you accepted it.", "focus goes from what is gone to the file's row")
    xinput.capture(os.path.join(OUT, "changed.png"))
    drawn_whole("the changed question", buttons=True)
    check("Tab reaches Accept", tab_to(f"Accept the {FILE}"), passed)
    write_project("odd", "--other")
    check("the file changes under it: it is drawn anew", wait_for(lambda: "--other" in names() and "--more" not in names()), names())
    settles_on(f"Not now: {FILE}", "and the keyboard is on Not now, no longer on Accept")
    check("that it changed is said", says("The file changed while it was open here."), names())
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


Atspi.init()
tree = []
try:
    {"first": scenario_first, "second": scenario_second, "project": scenario_project}[SCENARIO]()
finally:
    tree = [entry for entry in entries() if entry["name"]]
    with open(os.path.join(OUT, "drive.json"), "w") as handle:
        json.dump({"scenario": SCENARIO, "checks": checks, "tree": tree}, handle, indent=1)
failed = [entry for entry in checks if not entry["ok"]]
print(f"{len(checks) - len(failed)} of {len(checks)} checks passed")
sys.exit(1 if failed else 0)
