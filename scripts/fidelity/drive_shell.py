#!/usr/bin/env python3
"""Drives a shell's view (feature 0045, stream B) on a made-up shell, which writes down each call the view makes in <out-dir>/acts.

Run by check-shell.sh, never directly: focus, keys, a dead key, a compose sequence, Ctrl+letter in a layout with no Latin letters, Saffron's own keys, copy and every way of pasting, the mouse,
the wheel, the scroll bar, the menu, a resize, and what a screen reader gets. F3 to F9 set the made-up shell (Gtk4Shell.UserShell.cs). Each step waits for what the view says came of it.
Writes <out-dir>/drive.json; exits non-zero when a check fails.
"""
import json
import os
import subprocess
import sys
import time

if os.environ.get("SAFFRON_FIDELITY_INNER") != "1":
    sys.exit("drive_shell: run this through scripts/fidelity/check-shell.sh; it sends synthetic input")

import gi  # noqa: E402

gi.require_version("Atspi", "2.0")
from gi.repository import Atspi, GLib  # noqa: E402

import xinput  # noqa: E402

OUT = sys.argv[1]
ACTS = os.path.join(OUT, "acts")
SHELL, MESSAGE = "The shell alone", "Message this thread"
COLUMN, LINE = 7.2, 20.4
CTRL_SHIFT = ("Control", "Shift")
xinput.KEYSYMS.update({f"F{number}": 0xFFBD + number for number in range(1, 13)})
xinput.KEYSYMS.update({"Menu": 0xFF67, "KP_Enter": 0xFF8D, "Alt": 0xFFE9, "grave": 0x60})
checks = []


def check(name, ok, detail=""):
    checks.append({"check": name, "ok": bool(ok), "detail": str(detail)})
    print(("ok   " if ok else "FAIL ") + name + (f": {detail}" if detail and not ok else ""), flush=True)


def acts():
    try:
        with open(ACTS, encoding="utf-8") as file:
            return file.read().splitlines()
    except FileNotFoundError:
        return []


def wait_for(condition, seconds=10.0):
    end = time.time() + seconds
    while time.time() < end:
        if condition():
            return True
        time.sleep(0.05)
    return False


def does(what, act, expected, only=None):
    """Does `act`, and checks that exactly `expected` came of it, of the kinds in `only` when given. What must not come is told by F8, a key that does nothing, which comes after it."""
    before = len(acts())
    act()
    settle(before)
    came = [one for one in acts()[before:] if not one.startswith("key F8") and (only is None or one.split()[0] in only)]
    check(what, came == expected, f"{came} for {expected}")


def settle(before):
    if has_keys():
        xinput.key("F8")
        wait_for(lambda: any(one.startswith("key F8") for one in acts()[before:]))
    else:
        # Nothing can be asked of a shell that hasn't the keys: what the pointer or the clipboard does is written by now.
        time.sleep(0.5)


def has_keys():
    return next((one for one in reversed(acts()) if one.startswith("keys ")), "keys False") == "keys True"


def walk(node):
    try:
        yield node
        for index in range(node.get_child_count()):
            child = node.get_child_at_index(index)
            if child is not None:
                yield from walk(child)
    except GLib.Error:
        return


def find(name, role=None):
    desktop = Atspi.get_desktop(0)
    for index in range(desktop.get_child_count()):
        application = desktop.get_child_at_index(index)
        if application is None or "affron" not in (application.get_name() or ""):
            continue
        for node in walk(application):
            try:
                if node.get_name() == name and (role is None or node.get_role_name() == role) and node.get_state_set().contains(Atspi.StateType.SHOWING):
                    return node
            except GLib.Error:
                continue
    return None


def box():
    extents = Atspi.Component.get_extents(find(SHELL), Atspi.CoordType.WINDOW)
    return extents.x, extents.y, extents.width, extents.height


def cell(column, row):
    """The middle of a cell on the screen."""
    x, y, _, _ = box()
    return x + 16 + (column + 0.5) * COLUMN, y + 10 + round(row * LINE) + 10


def clip(text, selection="clipboard"):
    # xclip stays and answers for the selection until another program takes it.
    subprocess.run(["xclip", "-selection", selection, "-in"], input=text.encode(), check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)


def clipped(selection="clipboard"):
    try:
        return subprocess.run(["xclip", "-selection", selection, "-out"], capture_output=True, timeout=5, check=False).stdout.decode()
    except subprocess.TimeoutExpired:
        return None


def layout(*arguments):
    subprocess.run(["setxkbmap", *arguments], check=True)
    time.sleep(0.5)  # X tells the app of the new keys, and the app tells nobody


def code(keycode, modifiers=()):
    """A key by its place on the keyboard: what it types is the layout's."""
    held = [xinput._x.XKeysymToKeycode(xinput._d, xinput.KEYSYMS[name]) for name in modifiers]
    for one in held:
        xinput._t.XTestFakeKeyEvent(xinput._d, one, 1, 0)
    for down in (1, 0):
        xinput._t.XTestFakeKeyEvent(xinput._d, keycode, down, 0)
    for one in reversed(held):
        xinput._t.XTestFakeKeyEvent(xinput._d, one, 0, 0)
    xinput._sync()
    time.sleep(0.1)


def key(name, modifiers=()):
    return lambda: xinput.key(name, modifiers)


# ---- What is shown takes no keys by itself (AC-10a) ----

check("the view is there, with the role of a terminal", wait_for(lambda: find(SHELL, "terminal") is not None))
check("it told the shell its size", wait_for(lambda: any(one.startswith("size ") for one in acts())), acts())
check("and took no keys", not any(one.startswith(("keys", "focus")) for one in acts()), acts())
xinput.key("x")
check("a key typed before it has them isn't its", not any(one.startswith("key ") for one in acts()), acts())
xinput.capture(os.path.join(OUT, "without-keys.png"))


def painted_whole(when):
    """GTK paints only what it finds has changed: all of it painted again must look the same."""
    left, top, wide, tall = box()

    def view():
        return [row[3 * left:3 * (left + wide)] for row in xinput.pixels()[2][top:top + tall]]

    part = view()
    xinput.expose()
    again = view()
    other = [(at // 3, down, part[down][at] - again[down][at]) for down in range(tall) for at in range(3 * wide) if part[down][at] != again[down][at]]
    check(f"nothing was left unpainted {when}", not other, (len(other), other[:3], other[-3:]))


painted_whole("at first")

# ---- Focus and keys (AC-10) ----

xinput.click(*cell(30, 2))
check("a press gives it the keys", wait_for(has_keys), acts())
check("and the shell is told", "focus True" in acts(), acts())
does("letters, and a capital", lambda: [xinput.key("l"), xinput.key("s"), xinput.key("a", ("Shift",))],
     ["key Character [l] None", "key Character [s] None", "key Character [A] Shift"])
xinput.capture(os.path.join(OUT, "typed.png"))
does("Return, Tab, Escape and Backspace", lambda: [xinput.key(name) for name in ("Return", "Tab", "Escape", "BackSpace")],
     ["key Enter [] None", "key Tab [] None", "key Escape [] None", "key Backspace [] None"])
does("Shift+Tab", key("Tab", ("Shift",)), ["key Tab [] Shift"])
does("the arrows, Page Up, Home and F1", lambda: [xinput.key(name) for name in ("Up", "Left", "Prior", "Home", "F1", "F10")],
     ["key Up [] None", "key Left [] None", "key PageUp [] None", "key Home [] None", "key F1 [] None", "key F10 [] None"])
does("Ctrl+C, Ctrl+D and Ctrl+K, which is the window's elsewhere", lambda: [xinput.key(name, ("Control",)) for name in "cdk"],
     ["key Character [c] Control", "key Character [d] Control", "key Character [k] Control"])
does("Ctrl+N and Ctrl+O, the window's too", lambda: [xinput.key(name, ("Control",)) for name in "no"], ["key Character [n] Control", "key Character [o] Control"])
does("Alt with a letter and with an arrow", lambda: [xinput.key("b", ("Alt",)), xinput.key("Left", ("Alt",))], ["key Character [b] Alt", "key Left [] Alt"])
does("Ctrl+Shift with a letter is never the shell's", key("j", CTRL_SHIFT), [])
does("the keypad's Enter", key("KP_Enter"), ["key KeypadEnter [] None"])

xinput.hold("Right", True)
time.sleep(1.2)
xinput.hold("Right", False)
repeats = [one for one in acts() if one == "key Right [] None"]
check("a held key repeats", len(repeats) > 3, len(repeats))

# ---- Input methods ----

layout("us", "-variant", "intl")
does("a dead key and its letter are one text", lambda: [code(48), code(26)], ["text [é]"], only=("key", "text"))
does("a dead key and a space is the accent", lambda: [code(48), code(65)], ["text [']"], only=("key", "text"))
layout("us", "-variant", "", "-option", "compose:ralt")


underlined = False


def compose():
    """The first two keys, a look at what is shown of them, and the third."""
    global underlined
    code(108)
    code(32)

    def line_under():
        # A line of the text's own ink 16 under the top of the row: nothing else on the row is as wide and as thin.
        width, _, rows = xinput.pixels()
        left, top, _, _ = box()
        x, y = left + 16 + round(47 * COLUMN), top + 10 + round(4 * LINE) + 16
        under, over = (rows[at][3 * x:3 * (x + 20 * 7)] for at in (y, y - 1))
        lit = sum(1 for at in range(0, len(under), 3) if under[at] > 120 and over[at] < 120)
        return lit >= 5

    underlined = wait_for(line_under, 3.0)
    xinput.capture(os.path.join(OUT, "composing.png"))
    code(54)


does("a compose sequence", compose, ["text [©]"], only=("key", "text"))
check("which is shown, underlined, while it is made", underlined or os.environ.get("GTK_IM_MODULE") != "gtk-im-context-simple")
layout("us,ru", "-option", "")
layout("ru,us")
does("Cyrillic is typed whole", lambda: code(38), ["key Character [ф] None"])
does("Ctrl+C in a Cyrillic layout", lambda: code(54, ("Control",)), ["key Character [c] Control"])
layout("us")

# ---- Copy and paste (AC-10, AC-14) ----

clip("echo one")
does("Ctrl+Shift+V pastes", key("v", CTRL_SHIFT), ["paste [echo one]"])
xinput.key("F6")
does("a paste that asks sends nothing", key("v", CTRL_SHIFT), ["asks echo one"])
does("until the user says yes", key("F9"), ["confirmed True"], only=("paste", "confirmed"))
clip("in the middle", "primary")
does("the middle button pastes the selection of the display", lambda: xinput.click(*cell(20, 3), n=2), ["paste [in the middle]"])
clip("two\nlines\n")
does("line ends arrive as they are", key("v", CTRL_SHIFT), ["paste [two\\nlines\\n]"])

xinput.key("F4")  # no blinking: the cursor's own change between two looks at the pixels is no fault
x, y = cell(3, 1)
does("a drag selects", lambda: xinput.drag(x - 4, y, *cell(12, 1)), ["select Character 1,3"], only=("select",))
check("what is selected is there for the middle button", wait_for(lambda: clipped("primary") == "what was selected"), clipped("primary"))
check("and isn't copied", clipped() == "two\nlines\n", clipped())
xinput.capture(os.path.join(OUT, "selected.png"))
painted_whole("by a selection")
does("Ctrl+Shift+C reaches no program", key("c", CTRL_SHIFT), [])
check("and copies", wait_for(lambda: clipped() == "what was selected"), clipped())
does("two presses select a word", lambda: xinput.double_click(*cell(8, 1)), ["select Character 1,8", "select Word 1,8"], only=("select",))
xinput.key("F4")

# ---- The mouse ----


def wheel(clicks, down):
    xinput.move(*cell(5, 2))
    xinput.scroll(clicks, down)


does("the wheel is three lines a click", lambda: [wheel(1, True), wheel(1, False)], ["wheel 3 5,2 None", "wheel -3 5,2 None"])
does("the right button asks for the menu", lambda: xinput.click(*cell(10, 1), n=3), [f"menu {round(16 + 10.5 * COLUMN)},{10 + 20 + 10}"])
does("the menu key is no key of the shell's", key("Menu"), [], only=("key",))
menus = [one for one in acts() if one.startswith("menu ")]
check("and asks for the menu too", len(menus) == 2, menus)

xinput.key("F5")
does("a program that wants the mouse gets it", lambda: xinput.drag(*cell(4, 1), *cell(6, 1), steps=2),
     ["mouse Press Left 4,1 None", "mouse Move Left 5,1 None", "mouse Move Left 6,1 None", "mouse Release Left 6,1 None"])
xinput.hold("Shift", True)
before = len(acts())
xinput.drag(*cell(4, 1), *cell(9, 1))
xinput.hold("Shift", False)
settle(before)
check("Shift selects in it", [one.split()[0] for one in acts()[before:] if one.split()[0] in ("mouse", "select")] == ["select"], acts()[before:])
does("the middle button is the program's then", lambda: xinput.click(*cell(4, 1), n=2), ["mouse Press Middle 4,1 None", "mouse Release Middle 4,1 None"])
xinput.key("F5")

xinput.key("F7")
time.sleep(0.4)
left, top, width, height = box()
xinput.capture(os.path.join(OUT, "scrolled.png"))
before = len(acts())
xinput.drag(left + width - 6, top + height - 8, left + width - 6, top + 2)
settle(before)
scrolls = [int(one.split()[1]) for one in acts()[before:] if one.startswith("scroll ")]
check("the scroll bar goes to the first line", scrolls and scrolls[-1] == 0 and scrolls == sorted(scrolls, reverse=True), scrolls)
check("and selects nothing", not any(one.startswith("select") for one in acts()[before:]), acts()[before:])

# ---- A screen reader (AC-12) ----

node = find(SHELL, "terminal")
text = Atspi.Text.get_text(node, 0, -1)
rows = text.split("\n")
check("it reads the screen", rows[1] == " M src/core/session.ts" and rows[4].startswith("provider-interface feat/provider-interface> ls"), rows[:5])
check("and the caret, in characters", Atspi.Text.get_caret_offset(node) == Atspi.Text.get_character_count(node) - text.count("\n", text.index("> ls")) or
      text[:Atspi.Text.get_caret_offset(node)].endswith(rows[4]), (Atspi.Text.get_caret_offset(node), len(text)))
line = Atspi.Text.get_string_at_offset(node, text.index("src/core"), Atspi.TextGranularity.LINE)
check("a line at a place", line.content.rstrip("\n") == rows[1], line.content)
word = Atspi.Text.get_string_at_offset(node, text.index("src/core"), Atspi.TextGranularity.WORD)
check("a word at a place", word.content.strip() == "src/core/session.ts", word.content)

heard = []


def hear(event):
    heard.append((event.type, event.detail1, event.any_data if isinstance(event.any_data, str) else ""))


listener = Atspi.EventListener.new(hear)
listener.register("object:text-changed")
listener.register("object:text-caret-moved")
xinput.click(*cell(30, 2))
xinput.key("z")
context = GLib.MainContext.default()


def told():
    while context.iteration(False):
        pass
    return any(kind.startswith("object:text-changed:insert") and said == "z" for kind, _, said in heard) and any(kind.startswith("object:text-caret-moved") for kind, _, _ in heard)


check("a typed letter is told as one letter, and where the caret went", wait_for(told), heard)
check("and nothing else is read out again", sum(len(said) for kind, _, said in heard if kind.startswith("object:text-changed:insert")) == 1, heard)

# ---- Leaving, and a resize (AC-10, AC-11) ----

xinput.key("grave", ("Control",))
check("Ctrl+` leaves", wait_for(lambda: "leave" in acts() and not has_keys()), acts()[-5:])
check("and the shell is told", acts()[-1] == "keys False" or "focus False" in acts()[-3:], acts()[-3:])
painted_whole("in the end")

# The key left of 1, whatever it types; Portuguese's "\\" is a shell's with Ctrl.
for name in (("us", "-variant", "intl"), ("de",), ("fr",), ("es",), ("se",)):
    layout(*(name if len(name) > 1 else (*name, "-variant", "")))
    xinput.click(*cell(30, 2))
    wait_for(has_keys)
    before = len(acts())
    code(49, ("Control",))
    check(f"Ctrl and the key left of 1 leaves: {' '.join(name)}", wait_for(lambda: "leave" in acts()[before:] and not has_keys()) and not any(one.startswith(("key ", "text ")) for one in acts()[before:]),
          acts()[before:])
layout("pt", "-variant", "")
xinput.click(*cell(30, 2))
wait_for(has_keys)
does("in Portuguese it is the shell's", lambda: code(49, ("Control",)), ["key Character [\\] Control"])
layout("us", "-variant", "")
code(49, ("Control",))
wait_for(lambda: not has_keys())

before = len(acts())
xinput.key("y")
time.sleep(0.4)
check("keys then go to the message", not any(one.startswith("key ") for one in acts()[before:]), acts()[before:])

# Text dragged out of the message and let go of over the shell is pasted, and takes no keys there.
for letter in "dropped":
    xinput.key(letter)
xinput.key("a", ("Control",))
extents = Atspi.Component.get_extents(find(MESSAGE), Atspi.CoordType.WINDOW)
before = len(acts())
xinput.move(extents.x + 24, extents.y + 12)
xinput.button(1, True)
to_x, to_y = cell(20, 2)
for step in range(1, 25):
    xinput.move(extents.x + 24 + (to_x - extents.x - 24) * step / 24, extents.y + 12 + (to_y - extents.y - 12) * step / 24)
time.sleep(0.3)  # the drag's own windows answer each other over X, and nothing tells of it
xinput.button(1, False)
check("text let go of over it is pasted", wait_for(lambda: "paste [ydropped]" in acts()[before:]), acts()[before:])
check("and it has no keys for it", not has_keys(), acts()[before:])

# Return held down from elsewhere as a press gives the shell the keys: it repeats, and none of it is the shell's (AC-10a).
before = len(acts())
xinput.hold("Down", True)
time.sleep(0.8)
xinput.click(*cell(30, 2))
time.sleep(0.8)
check("a key held since before has reached no shell", has_keys() and not any(one.startswith("key Down") for one in acts()[before:]), acts()[before:])
xinput.hold("Down", False)
does("pressed again it does", key("Down"), ["key Down [] None"])

before = len(acts())
splitter = find("Terminal height")
extents = Atspi.Component.get_extents(splitter, Atspi.CoordType.WINDOW)
xinput.drag(extents.x + 300, extents.y + 3, extents.x + 300, extents.y - 57)
check("a higher drawer has more rows", wait_for(lambda: any(one.startswith("size ") for one in acts()[before:])), acts()[before:])
sizes = [tuple(map(int, one.split()[1].split("x"))) for one in acts() if one.startswith("size ")]
check("three of them, and as many columns", sizes[-1][0] == sizes[0][0] and sizes[-1][1] - sizes[0][1] in (2, 3), sizes)
xinput.capture(os.path.join(OUT, "higher.png"))

# ---- Another shell, and none ----



def prompt():
    """The pixels of the first row's text."""
    left, top, _, _ = box()
    return [bytes(row[3 * (left + 16):3 * (left + 440)]) for row in xinput.pixels()[2][top + 10:top + 30]]


xinput.click(*cell(30, 2))
wait_for(has_keys)
layout("us", "-variant", "", "-option", "compose:ralt")
xinput.key("F3")
code(108)
code(32)
before = len(acts())
xinput.move(*cell(5, 2))
xinput.scroll(1, True)
check("another shell comes into the view", wait_for(lambda: "shows the second" in acts()[before:]), acts()[before:])
does("and gets nothing of what was half typed for the one before", lambda: code(54), ["key Character [c] None"], only=("key", "text"))
xinput.key("F3")
shown = prompt()
before = len(acts())
xinput.scroll(1, True)
check("then none does", wait_for(lambda: "shows none" in acts()[before:]), acts()[before:])


# What is under the view shows through: the made-up thread's command.
check("nothing of it stays on the screen", wait_for(lambda: not any(one == other for one, other in zip(prompt(), shown) if len(set(zip(*[iter(other)] * 3))) > 1)))
check("or for a screen reader", Atspi.Text.get_character_count(find(SHELL, "terminal")) == 0)

with open(os.path.join(OUT, "drive.json"), "w", encoding="utf-8") as file:
    json.dump(checks, file, indent=1, ensure_ascii=False)
failed = [one for one in checks if not one["ok"]]
print(f"{len(checks) - len(failed)} of {len(checks)} checks passed")
sys.exit(1 if failed else 0)
