#!/usr/bin/env python3
"""Drives the drawer's shells (feature 0045, stream C) on the fake engine, whose shells write what reaches them into <out-dir>/acts and act on what is typed after a slash.

Run by check-shell-page.sh, never directly. In order: Take over; scrolling back and the menu by their keys; Ctrl+` out and in; a held Return and a draft; the paste question; a dialog and a card that come by themselves; a tab that goes; the
folder's question; Run again with Return held; Split; closing the drawer; lines for the thread; closing tabs; the window's close.
Each step waits for what is shown or written to say so. "Nothing reached the shell" is judged after a key of the drive's own arrived where it should, as that one was typed later.
"""
import os
import subprocess
import sys
import time

if os.environ.get("SAFFRON_FIDELITY_INNER") != "1":
    sys.exit("drive_shell_page: run this through scripts/fidelity/check-shell-page.sh; it sends synthetic input")

import xinput  # noqa: E402
from shell_page import (MESSAGE, Atspi, box_of, check, checks, click, comes, focused, goes, has, message, names, node_of, on_tab, settles_on, shell_view, shown, start, tab_of,  # noqa: E402
                        type_text, wait_for)

OUT = sys.argv[1]
APP_PID = int(os.environ["APP_PID"])
TAKE_OVER, NEW, SPLIT = "Take over in the terminal", "New shell", "Split"
PASTE, RUN_AGAIN, PUT = "Paste this text into Shell 1?", "Run again in my shell", "Put on my prompt"
ACCENT = (0x61, 0xAF, 0xEF)
subprocess.run(["setxkbmap", "us"], check=True)
xinput.KEYSYMS.update({"/": 0x2F, "grave": 0x60, "Menu": 0xFF67})
start(OUT)


# ---- what reached the shells ----

def acts():
    try:
        with open(os.path.join(OUT, "acts"), encoding="utf-8") as file:
            return file.read().splitlines()
    except FileNotFoundError:
        return []


def arrives(act, since, what):
    return check(what, wait_for(lambda: act in acts()[since:]), acts()[since:])


def typed_in(since, shell):
    """The characters that reached that shell since then."""
    start = f"{shell} key "
    return "".join(act[len(start):] for act in acts()[since:] if act.startswith(start) and len(act) == len(start) + 1)


def keys_since(since):
    return [act for act in acts()[since:] if " key " in act or " text " in act or act.endswith((" pasted", " confirmed"))]


def say(shell, command):
    """Types `command` in the shell, with Return, and waits until the fake did it."""
    since = len(acts())
    type_text(command)
    xinput.key("Return")
    return arrives(f"{shell} did {command}", since, f"{command} is typed in Shell {shell}")


def reaches_message(letters, since, what):
    """Typed letters go to the message; they were typed last, so what was typed before them went where it was going."""
    before = message()
    type_text(letters)
    ok = wait_for(lambda: message() == before + letters, 5.0)
    return check(what, ok and not keys_since(since), (message(), acts()[since:]))


def goes_nowhere(since, bar, what):
    """Typed letters go to the shell's bar, which does nothing with them; Tab after them moves on, so all of them have been handled."""
    check("the keys are on the shell's bar", wait_for(lambda: (focused() or "").startswith(f"Your shell, Shell {bar}"), 6.0), focused())
    before = message()
    type_text("nn")
    xinput.key("Return")
    xinput.key("Tab")
    moved = wait_for(lambda: not (focused() or "").startswith("Your shell"), 6.0)
    return check(what, moved and not keys_since(since) and message() == before, (focused(), acts()[since:], message()))


def press_shell(shell):
    since = len(acts())
    extents = Atspi.Component.get_extents(shell_view(shell), Atspi.CoordType.WINDOW)
    xinput.click(extents.x + extents.width / 2, extents.y + 80)
    return arrives(f"{shell} focus", since, f"a press in Shell {shell} gives it the keys")


def press_field(beside=False):
    extents = Atspi.Component.get_extents(node_of("Token"), Atspi.CoordType.WINDOW)
    xinput.click(*((extents.x + 40, extents.y - 3) if beside else (extents.x + extents.width / 2, extents.y + extents.height / 2)))


# ---- Take over (AC-17), and the way in and out (AC-10) ----

click(TAKE_OVER, "Take over is pressed on the rounds card")
arrives("1 focus", 0, "a shell opens, and has the keys")

def types_to_nothing():
    """Return, a text and Return go to nothing (infosec L-5): what is typed in the message after them is all there is in it, and nothing was sent."""
    time.sleep(0.6)  # GTK moves the keyboard only after it has drawn, and says so to nobody (L-7)
    before = names()
    check("nothing has the keyboard a while after the dialog closed", focused() is None, focused())
    type_text("secret")
    xinput.key("Return")
    xinput.key("space")
    time.sleep(0.6)
    check("and Return and Space press nothing", names() == before and focused() is None, (focused(), sorted(set(names()) ^ set(before))))
    node = Atspi.Component.get_extents(node_of(MESSAGE), Atspi.CoordType.WINDOW)
    xinput.click(node.x + node.width / 2, node.y + node.height / 2)
    type_text("z")
    check("a text and a second Return typed on go nowhere: the message has only what is typed in it after a press", wait_for(lambda: message() == "z"), message())
    check("and nothing was sent", not any("secret" in name for name in names()))


def ends():
    failed = checks.count(False)
    print(f"all {len(checks)} checks passed" if not failed else f"{failed} of {len(checks)} checks failed")
    sys.exit(1 if failed else 0)


def typed_reaches_no_shell(what, text="rm"):
    """Letters and Return, then a key of the drive's own that Saffron answers: all typed before it has been handled."""
    since = len(acts())
    type_text(text)
    time.sleep(0.6)
    return check(what, not keys_since(since), acts()[since:])


if sys.argv[2:] == ["whole"]:
    BACK, WHOLE = "Back to the thread", ("f", ("Control", "Shift"))
    message_before = message()

    # Out of the shell, and the changes over the window.
    xinput.key("grave", ("Control",))
    wait_for(lambda: not (focused() or "").startswith("Shell"))
    xinput.key(*WHOLE)
    comes(BACK, "Ctrl+Shift+F fills the window")
    check("the shell isn't shown", shell_view(1) is None)
    typed_reaches_no_shell("what is typed there reaches no shell")

    # The shell's key: the thread first, and then the shell that is seen has the keys.
    since = len(acts())
    xinput.key("grave", ("Control",))
    arrives("1 focus", since, "Ctrl+` gives the shell the keys")
    check("with the thread and the shell shown", not has(BACK) and shell_view(1) is not None and (focused() or "").startswith("Shell 1"), focused())
    since = len(acts())
    type_text("ls")
    check("what is typed is that shell's", wait_for(lambda: typed_in(since, 1) == "ls"), acts()[since:])

    # The key pressed in the shell itself.
    since = len(acts())
    xinput.key(*WHOLE)
    if comes(BACK, "Ctrl+Shift+F in the shell fills the window"):
        check("the shell let go of the keys", wait_for(lambda: "1 blur" in acts()[since:]), acts()[since:])
        typed_reaches_no_shell("and gets none of what is typed on")

    # The drawer's key.
    since = len(acts())
    xinput.key("t", ("Control", "Shift"))
    goes(BACK, "Ctrl+Shift+T goes back to the thread")
    check("with the drawer open", wait_for(lambda: shell_view(1) is not None))

    # Settings over the thread: its keys are the thread's no longer.
    click("Settings", "Settings is opened")
    check("the thread isn't shown", wait_for(lambda: shell_view(1) is None))
    since = len(acts())
    xinput.key("grave", ("Control",))
    typed_reaches_no_shell("Ctrl+` there gives no shell the keys")
    xinput.key(*WHOLE)
    time.sleep(0.6)
    click("Workspace", "back to the thread")
    check("which is as it was", wait_for(lambda: shell_view(1) is not None) and not has(BACK), names()[-20:])
    check("nothing was written or sent in the message", message() == message_before, message())
    ends()

if sys.argv[2:] == ["away"]:
    # The window is at the back as a dialog opens that nobody asked for (infosec L-6, feature 0048). The user comes back, and types on where they typed.
    since = len(acts())
    say(1, "/away")
    window = xinput.another_window()
    arrives("1 blur", since, "the window goes to the back")
    comes("Add a token", "a dialog with a field opens there")
    check("while the window is still at the back", "1 focus" not in acts()[since:], acts()[since:])
    since = len(acts())
    xinput.close_window(window)
    arrives("1 focus", since, "as the window comes back the shell has the keys again")
    type_text("ls")
    xinput.key("Return")
    arrives("1 key Enter", since, "and gets what is typed on")
    check("all of it", typed_in(since, 1) == "ls", acts()[since:])
    check("the dialog still waits", has("Add a token") and not any("answered" in act for act in acts()))
    time.sleep(0.6)
    press_field(beside=True)
    typed = len(acts())
    type_text("abc")
    xinput.key("Return")
    arrives("1 answered 1", since, "a press 3 px over its field takes the keys, and Return saves what is typed there")
    check("the shell had none of it", not keys_since(typed), acts()[typed:])
    goes("Add a token", "the dialog closes")

    # The same, and the shell ends before the window comes back.
    press_shell(1)
    since = len(acts())
    say(1, "/awaygone")
    window = xinput.another_window()
    comes("Add a token", "the dialog opens at the back again")
    check("and the shell ends there", wait_for(lambda: shell_view(1) is None) and "1 focus" not in acts()[since:], acts()[since:])
    since = len(acts())
    xinput.close_window(window)
    settles_on("Cancel", "as the window comes back the no has the keyboard")
    type_text("secret")
    xinput.key("Return")
    arrives("1 answered 0", since, "and what is typed on is not the field's: Return answers no")
    goes("Add a token", "the dialog closes")
    types_to_nothing()
    ends()

if sys.argv[2:] == ["last"]:
    # The only shell ends under a dialog, and its bar goes with it. GTK would find the keyboard a place by itself, which the next key presses.
    say(1, "/token")
    comes("Add a token", "a dialog shows while the shell keeps its keys")
    say(1, "/gone")
    settles_on("Cancel", "the shell is gone, and the no has the keyboard")
    xinput.key("Return")
    goes("Add a token", "Return answers no")
    types_to_nothing()
    ends()

check("the card waits as it did", has(TAKE_OVER) and has("One more round"), names()[-40:])
type_text("hi")
arrives("1 key i", 0, "what is typed reaches it")
check("each once and in order", typed_in(0, 1) == "hi", acts())
xinput.capture(os.path.join(OUT, "one.png"))
OPEN_BELOW, OPEN_CLOSED = "Your shell is open below. The workflow waits for your choice here.", "Your shell is open."
comes(OPEN_BELOW, "the card says where the shell is (DQ-411)")

# ---- The oldest line, a page back, the end (DQ-399) ----

JUMP = "Jump to the end"
xinput.key("Return")
say(1, "/long")
check("at the end there is no Jump to the end", not has(JUMP))
xinput.key("Prior", ("Shift",))
comes(JUMP, "Shift+Page Up goes back, and Jump to the end shows")
xinput.capture(os.path.join(OUT, "scrolled-back.png"))
xinput.key("End", ("Shift",))
goes(JUMP, "Shift+End goes to the end")
xinput.key("Home", ("Shift",))
comes(JUMP, "Shift+Home goes to the oldest line")
since = len(acts())
click(JUMP, "Jump to the end is pressed")
goes(JUMP, "and the end is in view")
type_text("k")
arrives("1 key k", since, "with the keys in the shell still")
xinput.key("Return")

# ---- The menu by its keys (DQ-400) ----

for chord, words in ((("m", ("Control", "Shift")), "Ctrl+Shift+M"), (("Menu", ()), "the Menu key")):
    since = len(acts())
    xinput.key(*chord)
    comes("Select all", f"{words} opens the menu")
    check("with all of its items", all(any(name.startswith(item) for name in names()) for item in ("Copy", "Paste", "Send selection to thread")), names()[-30:])
    xinput.capture(os.path.join(OUT, "menu.png"))
    # Held for longer than a key waits to repeat: a repeat that came as a press of its own would reach the shell (feature 0047, H-S14).
    xinput.hold("Escape", True)
    goes("Select all", "Escape closes it")
    arrives("1 focus", since, "and the shell, which had the keys, has them again")
    time.sleep(1.5)
    xinput.hold("Escape", False)
    type_text("q")
    arrives("1 key q", since, "what is typed after it is the shell's")
    check("which got nothing of the Escape: not its press, its repeats or its release", keys_since(since) == ["1 key q"], acts()[since:])
    since = len(acts())
    xinput.key("Escape")
    arrives("1 key Escape", since, "and a new Escape is the shell's")

# The user goes on in the message with the menu open: Escape and what is typed then are the message's, and the shell gets nothing (feature 0047, infosec).
def opens_from_shell():
    at_ = Atspi.Component.get_extents(shell_view(1), Atspi.CoordType.WINDOW)
    xinput.click(at_.x + 200, at_.y + 20, 3)
    comes("Select all", "the right button opens the shell's menu")
    return len(acts())


def nothing_reaches(since, what):
    time.sleep(0.5)  # a key that went to the shell all the same has come by now
    check(what, not keys_since(since) and "1 focus" not in acts()[since:], acts()[since:])


def empties_message():
    xinput.key("a", ("Control",))
    xinput.key("BackSpace")
    check("the message is empty again", wait_for(lambda: message() == "", 5.0), message())


since = opens_from_shell()
field = Atspi.Component.get_extents(node_of(MESSAGE), Atspi.CoordType.WINDOW)
xinput.click(field.x + field.width / 2, field.y + field.height / 2)
goes("Select all", "a press in the message closes the menu")
xinput.key("Escape")
type_text("rm")
nothing_reaches(since, "Escape and what is typed after it reach no shell")
check("Escape on the shell's bar goes to the message, which has the letters", message() == "rm", message())
empties_message()
press_shell(1)
since = opens_from_shell()
# The row of the thread that is open: another's, or a project's, would take the shell out of the window.
x, y, width, height = next(box for box in (box_of(name) for name in names() if name.startswith("Model calls behind a Provider")) if box[0] < 300)
xinput.click(x + width / 2, y + height / 2)
goes("Select all", "the menu goes as a press in the side panel takes the keys")
check("and they wait on the shell's bar, as the thread is shown again", wait_for(lambda: (focused() or "").startswith("Your shell, Shell 1"), 6.0), focused())
xinput.key("Escape")
type_text("rm")
nothing_reaches(since, "Escape and what is typed after it reach no shell there either")
check("they went to the message", message() == "rm", message())
empties_message()
press_shell(1)

# In a drawer this low the menu fits under a press at the top alone; lower down it ends at the drawer's foot, as near the press as it can be.
shell_box = Atspi.Component.get_extents(shell_view(1), Atspi.CoordType.WINDOW)
window_foot = max(Atspi.Component.get_extents(node, Atspi.CoordType.WINDOW).height for node, _, _ in shown() if node.get_role_name() in ("frame", "window"))
opened = {}
for part in (0.05, 0.5, 0.9):
    x, y = shell_box.x + 200, shell_box.y + round(shell_box.height * part)
    since = len(acts())
    xinput.click(x, y, 3)
    comes("Select all", "the right button opens the shell's menu")
    check("its first entry that can be chosen has the keyboard", wait_for(lambda: (focused() or "").startswith(("Copy", "Paste")), 6.0), focused())
    left, top, _, _ = box_of("Select all")
    _, foot, _, height = box_of("Send selection to thread")
    opened[part] = (left - x, top - y, top, foot + height)
    xinput.key("Escape")
    goes("Select all", "Escape closes it")
    arrives("1 focus", since, "and the shell has the keys again")
check("the shell's menu opens beside the press, however high that is", len({at[0] for at in opened.values()}) == 1, opened)
check("a press near the foot has it end there, always at one place", opened[0.5][2] == opened[0.9][2] and opened[0.9][3] <= window_foot, opened)
check("and a press near the top has it no lower than that", opened[0.05][2] <= opened[0.9][2] and opened[0.05][1] > 0, opened)

since = len(acts())
xinput.key("grave", ("Control",))
settles_on(MESSAGE, "Ctrl+` goes to the message")
reaches_message("draft", len(acts()), "and what is typed is the message's")
xinput.key("grave", ("Control",))
arrives("1 focus", since, "Ctrl+` goes back into the shell")

# A Return held in the shell, and Ctrl+` held out of it (infosec).
since = len(acts())
xinput.hold("Return", True)
check("a held Return repeats in the shell", wait_for(lambda: acts()[since:].count("1 key Enter") > 3), acts()[since:])
xinput.key("grave", ("Control",))
settles_on(MESSAGE, "Ctrl+` goes to the message with Return still held")
time.sleep(1.0)  # what would send it is a repeat, which only time brings
check("and the draft isn't sent by it", message() == "draft", message())
xinput.hold("Return", False)
xinput.key("grave", ("Control",))
check("back in the shell", wait_for(lambda: acts()[-1:] == ["1 focus"]), acts()[-3:])

# ---- The paste question (AC-14) ----

subprocess.run(["xclip", "-selection", "clipboard", "-in"], input=b"zqpasted\n", check=True)
say(1, "/paste")
since = len(acts())
xinput.key("v", ("Control", "Shift"), pause=0)
type_text("ab")
comes(PASTE, "the paste asks, and names the shell")
settles_on("Don't paste", "No has the keyboard")
check("nothing of it, and nothing typed since, is in the shell", not keys_since(since), acts()[since:])
xinput.capture(os.path.join(OUT, "paste.png"))
type_text("cd")
xinput.key("Escape")
goes(PASTE, "Escape closes it")
goes_nowhere(since, 1, "and the shell gets nothing typed after it")
press_shell(1)
say(1, "/paste")
since = len(acts())
xinput.key("v", ("Control", "Shift"))
comes(PASTE, "it asks again")
click("Paste", "Paste is pressed")
arrives("1 confirmed", since, "the paste is in the shell")
type_text("y")
arrives("1 key y", since, "and so are the keys, for the user pressed for it")
# A Return counts once the paste could be read (400 ms, which nothing shows).
time.sleep(0.6)
xinput.key("Return")
arrives("1 key Enter", since, "and a Return after it could be read")

# ---- What comes by itself (AC-10a) ----

since = len(acts())
type_text("/tell")
xinput.key("Return")
type_text("still")
comes("Still running", "a dialog that Saffron opens shows")
type_text("typing")
xinput.key("Return")
check("and every key goes on to the shell", wait_for(lambda: typed_in(since, 1) == "/tellstilltyping" and acts()[since:].count("1 key Enter") == 2), acts()[since:])
check("the dialog waits", has("Still running"))
since = len(acts())
xinput.key("grave", ("Control",))
settles_on("Close", "Ctrl+` goes to the dialog")
xinput.key("Return")
goes("Still running", "and Return closes it")
goes_nowhere(since + 1, 1, "the shell has not got the keys back by that")

press_shell(1)
since = len(acts())
type_text("/card")
xinput.key("Return")
type_text("yes")
xinput.key("Return")
comes("Allow once", "a card that asks shows")
type_text("go")
xinput.key("Return")
check("every key goes on to the shell", wait_for(lambda: typed_in(since, 1) == "/cardyesgo" and acts()[since:].count("1 key Enter") == 3), acts()[since:])
check("and the card isn't answered", has("Allow once"))
say(1, "/uncard")

# ---- A tab that goes, and the folder's question (AC-2a, AC-4) ----

say(1, "/folder")
click(NEW, "+ is pressed")
comes("Open the shell here?", "a folder with an agent's repository asks first")
settles_on("Cancel", "Cancel has the keyboard")
check("no shell is opened by that", not any(act.startswith("2 ") for act in acts()))
xinput.capture(os.path.join(OUT, "folder.png"))
click("Open here", "Open here is pressed")
arrives("2 focus", 0, "a second shell opens, and has the keys")
since = len(acts())
say(2, "/gone")
check("its tab is gone, and the first shell is shown", wait_for(lambda: shell_view(1) is not None and shell_view(2) is None), names()[-30:])
goes_nowhere(len(acts()), 1, "which gets nothing of what is typed on")

# A shell that ends under a dialog with a field, while the user types on: none of it is the field's, and Return saves nothing (infosec L-3, feature 0048).
press_shell(1)
say(1, "/folder")
click(NEW, "+ is pressed")
comes("Open the shell here?", "a second shell is asked about")
click("Open here", "Open here is pressed")
arrives("3 focus", 0, "and opens")
since = len(acts())
say(3, "/token")
comes("Add a token", "a dialog with a field shows, and the shell keeps its keys")
press_field()
type_text("abc")
xinput.key("Return")
goes("Add a token", "a press in its field takes the keys, and Return after what is typed there saves it")
check("with the field's yes, and the shell had none of it", wait_for(lambda: "3 answered 1" in acts()[since:]) and typed_in(since, 3) == "/token", acts()[since:])
press_shell(3)
since = len(acts())
say(3, "/token")
comes("Add a token", "it shows again, and the shell keeps its keys")
time.sleep(0.6)
type_text("/gone")
xinput.key("Return")
type_text("secret")
xinput.key("Return")
goes("Add a token", "with what is typed on, Return answers it once")
check("with no, not the field's yes", wait_for(lambda: "3 answered 0" in acts()[since:]), acts()[since:])

# ---- Run again (AC-15, AC-16) ----

press_shell(1)
say(1, "/again")
check("the draft is still in the message", message() == "draft", message())
click(tab_of("exited with code 1, npm test"), "the command's tab is pressed")
click(RUN_AGAIN, "Run again is pressed")
comes("Put this on the prompt of Shell 1?", "the text is asked about first")
settles_on("Cancel", "Cancel has the keyboard")
xinput.capture(os.path.join(OUT, "run-again.png"))
xinput.key("Tab")
settles_on(PUT, "Tab goes to the button that goes on")
since = len(acts())
xinput.hold("Return", True)
arrives("1 focus", since, "Return presses it, and the shell has the keys")
time.sleep(1.2)  # a repeat, which only time brings
check("the same Return, held, never reaches the shell", not keys_since(since), acts()[since:])
xinput.hold("Return", False)
time.sleep(0.2)
check("nor does its end", not keys_since(since), acts()[since:])
xinput.key("Return")
arrives("1 key Enter", since, "a new press does")

# ---- Split (AC-20) ----

click(SPLIT, "Split is pressed")
comes("Split, selected", "two are shown")
comes(RUN_AGAIN, "the command beside the shell")


def accent_over(x, width):
    """Whether the accent's line is over that part of the drawer, 2 px high under the bar's own line."""
    _, _, rows = xinput.pixels()
    top = box_of("Split, selected")[1] + 25
    return any(all(max(abs(rows[y][at * 3 + part] - ACCENT[part]) for part in range(3)) < 8 for at in range(int(x) + 20, int(x + width) - 20, 40)) for y in range(top, top + 20))


extents = Atspi.Component.get_extents(shell_view(1), Atspi.CoordType.WINDOW)
right = extents.x + extents.width + 1
press_shell(1)
check("the accent is over the shell while it has the keys", wait_for(lambda: accent_over(extents.x, extents.width) and not accent_over(right, extents.width)))
xinput.capture(os.path.join(OUT, "split.png"))
click("Output of npm test -- providers", "the command's text is pressed")
check("and over the command once that has", wait_for(lambda: accent_over(right, extents.width) and not accent_over(extents.x, extents.width)))
click("Split, selected", "Split is pressed again")
comes(SPLIT, "one is shown")

# ---- Lines for the thread (AC-18, AC-18a), and the drawer closed from inside ----

xinput.click(*on_tab(1))
extents = Atspi.Component.get_extents(shell_view(1), Atspi.CoordType.WINDOW)
xinput.drag(extents.x + 20, extents.y + 50, extents.x + 200, extents.y + 90)
comes("Send selection to thread", "lines are selected in the shell")
click("Send selection to thread", "and sent to the thread")
check("they are a chip that says whose they are", wait_for(lambda: any(name.startswith("Remove ") and "Selected in Shell 1, " in name and "from your shell" in name for name in names())), names()[-40:])
check("with where they go", any(name.startswith("This goes to ") for name in names()))
settles_on(MESSAGE, "and the message has the keyboard")
xinput.capture(os.path.join(OUT, "chip.png"))

press_shell(1)
xinput.key("t", ("Control", "Shift"))
goes("Close terminal", "Ctrl+Shift+T closes the drawer from inside a shell")
comes(OPEN_CLOSED, "the card says that the shell is open")
settles_on(MESSAGE, "and the message has the keyboard")
since = len(acts())
reaches_message("z", since, "what is typed is the message's")
xinput.key("t", ("Control", "Shift"))
comes("Close terminal", "it opens again")
check("the shell is there as it was, without the keys", wait_for(lambda: shell_view(1) is not None) and "1 focus" not in acts()[since:], acts()[since:])

# ---- Closing (AC-5) ----

press_shell(1)
say(1, "/vim")
xinput.move(*on_tab(1))
click("Close Shell 1", "the tab's x is pressed")
comes("Close Shell 1?", "with a program running it asks")
check("and names it", any("vim is running" in name for name in names()), names()[-20:])
xinput.key("Escape")
goes("Close Shell 1?", "Escape keeps it")
check("the shell is there", shell_view(1) is not None)

press_shell(1)
say(1, "/sudo")
click("Close", "the window's close button is pressed")
comes("Quit Saffron?", "it asks once for all shells")
xinput.capture(os.path.join(OUT, "quit.png"))
xinput.key("Escape")
goes("Quit Saffron?", "Escape keeps the window")
press_shell(1)
say(1, "/blind")
click("Close", "the window's close button is pressed when a look at the shells gives no answer")
comes("Saffron can't tell what runs in your shells. Quit anyway?", "it asks all the same")
settles_on("Cancel", "with the keys on Cancel")
xinput.capture(os.path.join(OUT, "quit-unknown.png"))
xinput.key("Return")
goes("Quit Saffron?", "Return keeps the window")
click("Close", "the window's close button is pressed again")
comes("Quit Saffron?", "it asks again")
click("End and quit", "End and quit is pressed")
comes("Still running", "what could not be ended is said before the window goes")
check("by its name", any("sudo" in name for name in names()))
xinput.key("Tab")
xinput.key("Return")


def ended():
    try:
        with open(f"/proc/{APP_PID}/stat", encoding="utf-8") as file:
            return file.read().rsplit(")", 1)[1].split()[0] == "Z"
    except FileNotFoundError:
        return True


check("then Saffron ends", wait_for(ended))
ends()
