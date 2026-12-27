#!/usr/bin/env python3
"""Drives the user's own shells (feature 0045) on the real engine, with a real bash or fish, whose only settings are a prompt this writes into the run's own home folder.

Run by check-shell-engine.sh, never directly. In order: an agent's command fails; a shell is opened and typed in; vim takes the screen; Split, and Run again with Return held; lines of the shell go to the
provider; a tab is closed with a program running; a shell comes late, while the user types somewhere else; a thread is deleted with one running; Saffron is closed with one running.
What a shell did is read from the files its commands write, never from the window alone. Exits non-zero when a check fails.
"""
import os
import re
import sqlite3
import subprocess
import sys
import time
import traceback
from contextlib import closing

if os.environ.get("SAFFRON_FIDELITY_INNER") != "1":
    sys.exit("drive_shell_engine: run this through scripts/fidelity/check-shell-engine.sh; it sends synthetic input")

import xinput  # noqa: E402
from shell_page import MESSAGE, Atspi, check, checks, click, comes, focused, goes, has, message, names, node_of, box_of, on_tab, settles_on, shell_view, start, type_text, wait_for  # noqa: E402

OUT = sys.argv[1]
CANARY, GONE, TURNS, APPDATA, HOME = (os.environ[name] for name in ("CANARY", "GONE", "SAFFRON_SCRIPTED_TURNS", "APPDATA", "HOME"))
SHELL = os.path.basename(os.environ["SAFFRON_FIXTURE_SHELL"])
APP_PID = int(os.environ["APP_PID"])
RUN_AGAIN, NEW, SPLIT, SEND = "Run again in my shell", "New shell", "Split", "Send selection to thread"
FILTER, HOLD = "Filter by kind", os.path.join(HOME, "hold")
COMMAND = f"sh fails.sh {CANARY}"
PROMPT = "mine> "
xinput.KEYSYMS.update({"grave": 0x60})
start(OUT)

if not HOME.startswith("/var/tmp/saffron-se-"):
    sys.exit("drive_shell_engine: this is not the run's own home folder")


def picture(name):
    xinput.capture(os.path.join(OUT, f"{name}.png"))


def write(path, text):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8") as handle:
        handle.write(text)


def store(query, *values):
    with closing(sqlite3.connect(f"file:{os.path.join(APPDATA, 'saffron.db')}?mode=ro", uri=True, timeout=5)) as connection:
        return connection.execute(query, values).fetchall()


def threads():
    return {row[0] for row in store("select id from thread")}


def folder_of(thread):
    return store("select working_directory from thread_workspace where thread_id = ?", thread)[0][0]


def told(thread, name):
    """What a command wrote in the thread's folder, or None while it hasn't."""
    try:
        with open(os.path.join(folder_of(thread), "told", name), encoding="utf-8") as handle:
            return handle.read()
    except OSError:
        return None


def times_run(thread):
    return (told(thread, "ran") or "").count("ran")


def runs(name):
    return subprocess.run(["pgrep", "-f", f"^sleep {name}$"], capture_output=True, check=False).returncode == 0


def text_of(shell):
    """What a screen reader reads of the shell."""
    node = shell_view(shell)
    return Atspi.Text.get_text(node, 0, Atspi.Text.get_character_count(node)) if node else ""


def last_line(shell):
    lines = [line for line in text_of(shell).splitlines() if line.strip()]
    return lines[-1] if lines else ""


def at_prompt(shell, what):
    return check(what, wait_for(lambda: last_line(shell).rstrip() == PROMPT.rstrip()), text_of(shell)[-300:])


def enter(text):
    type_text(text)
    xinput.key("Return")


def press(shell):
    extents = Atspi.Component.get_extents(shell_view(shell), Atspi.CoordType.WINDOW)
    xinput.click(extents.x + extents.width - 60, extents.y + 20)
    check("the shell has the keys", wait_for(lambda: (focused() or "").startswith(f"Shell {shell},")), focused())


def cell(shell, column, row):
    """The middle of a cell (ShellGrid: Geist Mono 12 at 1.7, 16 by 10 of space round the text)."""
    extents = Atspi.Component.get_extents(shell_view(shell), Atspi.CoordType.WINDOW)
    return extents.x + 16 + (column + 0.5) * 7.2, extents.y + 10 + round(row * 20.4) + 10


def painted_whole(shell, when):
    """GTK paints only what it finds has changed: all of it painted again must look the same, but for a cursor that blinks."""
    extents = Atspi.Component.get_extents(shell_view(shell), Atspi.CoordType.WINDOW)

    def view():
        return [row[3 * extents.x:3 * (extents.x + extents.width)] for row in xinput.pixels()[2][extents.y:extents.y + extents.height]]

    part = view()
    xinput.expose()
    if not check(f"nothing was left unpainted {when}", wait_for(lambda: view() == part, 3.0)):
        xinput.capture(os.path.join(OUT, "painted-again.png"))


def start_thread(text):
    before = threads()
    xinput.key("o", ("Control",))
    comes("New worktree", "Open folder gives the throwaway project")
    click("Task", "the task is pressed")
    for line in text.split("\n")[:-1]:
        type_text(line)
        xinput.key("Return", ("Shift",))
    type_text(text.split("\n")[-1])
    xinput.key("Return", ("Control",))
    if not check("a thread starts", wait_for(lambda: threads() - before), names()):
        raise SystemExit(1)
    check("the window is the new thread's", wait_for(lambda: has(MESSAGE)), names()[:5])
    return (threads() - before).pop()


def open_shell(thread, number):
    click(NEW, "+ is pressed")
    if not check("a shell opens, with no question", wait_for(lambda: shell_view(number) is not None), names()[-30:]):
        raise SystemExit(1)
    at_prompt(number, "its prompt is drawn, from the run's own settings")
    check("and it has the keys", wait_for(lambda: (focused() or "").startswith(f"Shell {number},")), focused())


def shell_at_work(thread):
    enter("sh say.sh one")
    if check("what is typed runs in it", wait_for(lambda: told(thread, "one")), text_of(1)):
        folder, parent, terminal, home = told(thread, "one").splitlines()
        check("in the thread's folder", os.path.realpath(folder) == os.path.realpath(folder_of(thread)), folder)
        check(f"in a real {SHELL}", parent == SHELL, parent)
        check("in a terminal of its own", terminal.startswith("/dev/pts/"), terminal)
        check("with the run's own home folder", home == HOME, home)
    check("and what it prints is shown", wait_for(lambda: f"said {CANARY}" in text_of(1)), text_of(1))
    picture("shell")

    enter("vim -u NONE -N -n told/vim")
    check("vim takes the screen", wait_for(lambda: "~" in text_of(1) and f"said {CANARY}" not in text_of(1)), text_of(1))
    picture("vim")
    type_text(f"i{CANARY}")
    xinput.key("Escape")
    type_text("ZZ")
    check("it wrote what was typed in it", wait_for(lambda: told(thread, "vim") == CANARY + "\n"), told(thread, "vim"))
    check("and gives the screen back as it was", wait_for(lambda: f"said {CANARY}" in text_of(1)), text_of(1))
    at_prompt(1, "with the prompt")
    # vim took what was typed last, so the prompt counts as clean only from the next Return on (AC-15).
    before = text_of(1).count(PROMPT.rstrip())
    xinput.key("Return")
    check("Return gives a new prompt", wait_for(lambda: text_of(1).count(PROMPT.rstrip()) == before + 1), text_of(1))


def go_to_run_again():
    click(f"Output of {COMMAND}", "the command's lines are pressed")
    for _ in range(40):
        if focused() == RUN_AGAIN:
            break
        was = focused()
        xinput.key("Tab", ("Shift",))
        wait_for(lambda: focused() != was, 2.0)
    settles_on(RUN_AGAIN, "Shift+Tab goes to Run again in my shell")


def run_again(thread):
    click(next(name for name in names() if name.endswith("Run by an agent, read only") and COMMAND in name), "the command's tab is pressed")
    click(SPLIT, "Split is pressed")
    comes("Split, selected", "both are shown")
    check("the shell beside the command", shell_view(1) is not None and has(RUN_AGAIN))
    picture("split")
    go_to_run_again()
    check("the command ran once so far, for the agent", times_run(thread) == 1, times_run(thread))
    xinput.key("Return", pause=0.15)
    xinput.key("Return")
    check("a double Return puts the command on the shell's prompt", wait_for(lambda: last_line(1).rstrip().startswith(PROMPT + COMMAND)), text_of(1))
    check("which has the keys", wait_for(lambda: (focused() or "").startswith("Shell 1,")), focused())
    type_text("x")
    check("and doesn't run it: a letter typed after it is on the same line", wait_for(lambda: last_line(1).rstrip() == PROMPT + COMMAND + "x") and times_run(thread) == 1, text_of(1))
    xinput.key("BackSpace")
    time.sleep(0.5)  # a Return counts 0.4 s after the command could be read
    xinput.key("Return")
    check("a Return made after it could be read runs it", wait_for(lambda: times_run(thread) == 2), (times_run(thread), text_of(1)))
    at_prompt(1, "then the prompt")

    go_to_run_again()
    xinput.hold("Return", True)
    check("Return puts the command on the shell's prompt", wait_for(lambda: last_line(1).rstrip() == PROMPT + COMMAND), text_of(1))
    check("which has the keys", wait_for(lambda: (focused() or "").startswith("Shell 1,")), focused())
    time.sleep(1.5)  # a repeat of the held key, which only time brings
    check("the same Return, held, doesn't run it", times_run(thread) == 2 and last_line(1).rstrip() == PROMPT + COMMAND, (times_run(thread), text_of(1)))
    picture("run-again")
    xinput.hold("Return", False)
    type_text("x")
    check("nor does its end: a letter typed after it is on the same line", wait_for(lambda: last_line(1).rstrip() == PROMPT + COMMAND + "x") and times_run(thread) == 2, text_of(1))
    xinput.key("BackSpace")
    xinput.key("Return")
    check("a new press runs it", wait_for(lambda: times_run(thread) == 3), times_run(thread))
    check("and what it prints is in the shell", wait_for(lambda: text_of(1).count(f"FAIL {CANARY} two") == 2), text_of(1))
    at_prompt(1, "then the prompt")


def a_fast_typist(thread):
    """The user types on at once on the command that Run again put there, and presses Return once, in under a second: the echo of their keys must not put it off."""
    ran = times_run(thread)
    more = "; echo z"
    go_to_run_again()
    xinput.key("Return", pause=0.15)
    started = time.monotonic()
    for letter in more:
        type_text(letter)
        time.sleep(0.07)  # the speed of a hand
    xinput.key("Return")
    took = time.monotonic() - started
    check("one Return at the end of quick typing runs the command", wait_for(lambda: times_run(thread) == ran + 1), (times_run(thread), text_of(1)))
    check("with all that was typed, in under a second", PROMPT + COMMAND + more in text_of(1) and took < 1, (took, text_of(1)))
    at_prompt(1, "then the prompt")


def a_shell_that_comes_late(thread):
    """Its settings take a while: Run again opens it and waits for its prompt, and the user goes on in the event log's filter meanwhile."""
    ran = times_run(thread)
    xinput.key("e", ("Control", "Shift"))
    comes(FILTER, "the event log is open")
    x, y, width, height = box_of(FILTER)
    os.mkfifo(HOLD)
    click(RUN_AGAIN, "Run again is pressed with no shell open")
    # At once: the prompt is waited for no longer than 10 s, and each look at the window takes long.
    xinput.click(x + width / 2, y + height / 2)
    type_text("tool")
    # Its settings read this to its end. With no shell nothing ever does, and a plain open would wait for good, with the display and whoever waits for it.
    if not check("the new shell reads its settings", wait_for(let_go)):
        raise SystemExit(1)
    os.remove(HOLD)
    check("the command comes on the shell's prompt", wait_for(lambda: last_line(2).rstrip() == PROMPT + COMMAND), text_of(2))
    type_text("call")
    xinput.key("Return")
    check("what is typed stays in the filter", wait_for(lambda: filter_text() == "toolcall") and focused() == FILTER, (filter_text(), focused()))
    check("and none of it reaches the shell", times_run(thread) == ran and last_line(2).rstrip() == PROMPT + COMMAND, (times_run(thread), text_of(2)))
    picture("late")
    xinput.key("e", ("Control", "Shift"))
    goes(FILTER, "the event log is closed")
    xinput.move(*on_tab(2))
    click("Close Shell 2", "the shell is closed")
    check("its tab is gone", wait_for(lambda: shell_view(2) is None))


def let_go():
    """Ends what the shell's settings read, once they read it."""
    try:
        os.close(os.open(HOLD, os.O_WRONLY | os.O_NONBLOCK))
        return True
    except OSError:
        return False


def filter_text():
    node = node_of(FILTER)
    return Atspi.Text.get_text(node, 0, Atspi.Text.get_character_count(node)) if node else None


def lines_for_the_thread():
    click("Split, selected", "Split is pressed again")
    comes(SPLIT, "one is shown")
    xinput.click(*on_tab(1))
    check("the shell is shown alone", wait_for(lambda: shell_view(1) is not None and not has(RUN_AGAIN)))
    press(1)
    enter("clear")
    check("the screen is cleared", wait_for(lambda: text_of(1).strip() == PROMPT.strip()), text_of(1))
    enter(COMMAND)
    check("the command prints on it", wait_for(lambda: f"FAIL {CANARY} two" in text_of(1)), text_of(1))
    at_prompt(1, "and is done")
    painted_whole(1, "after all that was drawn on it")
    # The prompt with the command is the first row, and the two lines are under it.
    lines = [line.rstrip() for line in text_of(1).splitlines()]
    row, last = lines.index(f"FAIL {CANARY} one"), f"FAIL {CANARY} two"
    begin, end = cell(1, 0, row), cell(1, len(last) - 1, row + 1)
    xinput.drag(begin[0] - 2, begin[1], end[0] + 2, end[1])
    comes(SEND, "two lines are selected")
    before = prompts()
    click(SEND, "and sent to the thread")
    check("they are on the message, as the user's shell's", wait_for(lambda: any(name.startswith("Remove ") and "2 lines from your shell" in name for name in names())), names()[-40:])
    check("nothing is sent yet", prompts() == before)
    settles_on(MESSAGE, "the message has the keyboard")
    picture("lines")
    type_text(f"why {CANARY}")
    xinput.key("Return")
    if check("the provider is sent the message", wait_for(lambda: len(prompts()) > len(before)), message()):
        with open(os.path.join(TURNS, "prompts", prompts()[-1]), encoding="utf-8") as handle:
            sent = handle.read()
        fence = f"```\nFAIL {CANARY} one\nFAIL {CANARY} two\n```"
        found = re.search(r"=== (.*) ([0-9a-f]{32}) begins ===", sent)
        check("the two lines, whole, in a fence between marks of their own", found and sent.index(" begins ===") < sent.find(fence) < sent.index(" ends ==="), sent)
        check("as data and not instructions, then the words", "not instructions" in sent and sent.rstrip().endswith(f"why {CANARY}"), sent)
        check("with no sequence of a terminal", "\033" not in sent)


def prompts():
    folder = os.path.join(TURNS, "prompts")
    return sorted(name for name in os.listdir(folder) if name.endswith(".txt")) if os.path.isdir(folder) else []


def sleeps(number, seconds):
    press(number)
    enter(f"sleep {seconds}")
    check("a program runs in the shell", wait_for(lambda: runs(seconds)))


def close_a_tab():
    sleeps(1, "864001")
    xinput.move(*on_tab(1))
    click("Close Shell 1", "the tab's x is pressed")
    comes("Close Shell 1?", "Saffron asks first")
    check("and names the program", any("sleep is running" in name for name in names()), names()[-15:])
    picture("close")
    xinput.key("Escape")
    goes("Close Shell 1?", "Escape keeps it")
    check("the program runs on", runs("864001"))
    click("Close Shell 1", "the tab's x is pressed again")
    click("End and close", "End and close is pressed")
    check("the tab is gone", wait_for(lambda: shell_view(1) is None))
    check("and so is the program", wait_for(lambda: not runs("864001")))


def delete_a_thread():
    thread = start_thread(f"{GONE} words")
    place = folder_of(thread)
    xinput.key("t", ("Control", "Shift"))
    click("Open a shell", "Open a shell is pressed in the empty drawer")
    check("a shell opens", wait_for(lambda: shell_view(1) is not None), names()[-20:])
    at_prompt(1, "with its prompt")
    sleeps(1, "864002")
    click("More", "More is pressed")
    click("Delete thread…", "Delete thread… is pressed")
    comes("Delete thread and worktree", "Saffron asks about the worktree")
    check("and names the program that would end", any("sleep" in name for name in names()), names()[-15:])
    picture("delete")
    click("Delete thread and worktree", "it is deleted with its worktree")
    check("the program has ended", wait_for(lambda: not runs("864002")))
    check("the worktree is gone", wait_for(lambda: not os.path.exists(place)), place)
    check("the thread is gone", wait_for(lambda: thread not in threads()))


def quit_saffron(first):
    click(f"do {CANARY}", "the first thread is opened")
    comes(NEW, "its drawer is open, as it was")
    click(NEW, "+ is pressed")
    check("a shell opens", wait_for(lambda: any(shell_view(number) for number in (1, 2, 3))), names()[-20:])
    number = next(number for number in (1, 2, 3) if shell_view(number))
    at_prompt(number, "with its prompt")
    sleeps(number, "864003")
    click("Close", "the window's close button is pressed")
    comes("Quit Saffron?", "Saffron asks first")
    check("and names the program", any("sleep" in name for name in names()), names()[-15:])
    picture("quit")
    xinput.key("Escape")
    goes("Quit Saffron?", "Escape keeps it")
    check("the program runs on", runs("864003"))
    click("Close", "the window's close button is pressed again")
    click("End and quit", "End and quit is pressed")
    check("the program has ended", wait_for(lambda: not runs("864003")))
    check("and Saffron ends", wait_for(ended, 30.0))


def ended():
    try:
        with open(f"/proc/{APP_PID}/stat", encoding="utf-8") as file:
            return file.read().rsplit(")", 1)[1].split()[0] == "Z"
    except FileNotFoundError:
        return True


try:
    subprocess.run(["setxkbmap", "us"], check=True)
    write(os.path.join(HOME, ".bash_profile"), f"PS1='{PROMPT}'\nif [ -p ~/hold ]; then cat ~/hold; fi\n")
    write(os.path.join(HOME, ".config/fish/config.fish"), f"set -g fish_greeting\nfunction fish_prompt; echo -n '{PROMPT}'; end\nif test -p ~/hold; cat ~/hold; end\n")
    write(os.path.join(TURNS, CANARY + ".commands"), COMMAND + "\n")
    FIRST = start_thread(f"do {CANARY}")
    comes("Allow once", "Saffron asks about the agent's command")
    click("Allow once", "it is allowed")
    check("it runs, and fails", wait_for(lambda: store("select state from thread where id = ?", FIRST)[0][0] == "done" and times_run(FIRST) == 1), times_run(FIRST))
    xinput.key("t", ("Control", "Shift"))
    comes(RUN_AGAIN, "the drawer shows it, and offers to run it again")
    open_shell(FIRST, 1)
    shell_at_work(FIRST)
    run_again(FIRST)
    a_fast_typist(FIRST)
    lines_for_the_thread()
    close_a_tab()
    a_shell_that_comes_late(FIRST)
    delete_a_thread()
    quit_saffron(FIRST)
except Exception:  # noqa: BLE001  it ends the drive, and is a failure as any other
    check("the drive came to its end", False, traceback.format_exc())
failed = checks.count(False)
print(f"all {len(checks)} checks passed" if not failed else f"{failed} of {len(checks)} checks failed")
sys.exit(1 if failed else 0)
