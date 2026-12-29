#!/usr/bin/env python3
"""Scrolls each list that has more in it than fits, with a real wheel and real keys (feature 0050, AC-1 to AC-3). Run by check-scrolling.sh, never directly. Scenarios:
  files    the Changes panel's files: the wheel to the last and back, Down, Page Down, Page Up, End and Home, in This round and in Whole thread; the row with the keyboard is always in view
  long     forty files under each other, in the panel and in the whole window: read from the first line to the last with the wheel and with Page Down, in both scopes; End and Home;
           a press on a file; folds; the header that stays at the top, and the wheel over it; the place in the whole window and back
  bar      the thin bar is drawn beside the files while the pointer is on them, and the diff's too
  side     the side panel's projects
  agents   the agents in the Agents and skills panel
  skill    a skill's files
  tabs     the terminal's tabs, sideways
  strip    the workflow strip's steps, sideways
  edge     the panel's edge: dragged, moved with the arrow keys, no further than 360 and what leaves the thread its width, and a double click back; none on a panel over the thread
  whole    the changes in the whole window and back: the button, its key and Escape; the same file, the same place, and the keyboard where it was
  view     a file drawn as a reply is: the wheel, the switch by key and by press, each form at its own place, Tab to its links, and a link's question and back
  request  a request that waits, over the whole window: Return held on "Show it" goes to the thread and answers nothing
What is looked at is where the items are, inside their list's box. Writes <out-dir>/drive.json and pictures; exits non-zero when a check fails.
"""
import json
import os
import re
import subprocess
import sys
import time

if os.environ.get("SAFFRON_FIDELITY_INNER") != "1":
    sys.exit("drive_scrolling: run this through scripts/fidelity/check-scrolling.sh; it sends synthetic input")

import gi  # noqa: E402

gi.require_version("Atspi", "2.0")
from gi.repository import Atspi  # noqa: E402

import xinput  # noqa: E402

OUT, SCENARIO = sys.argv[1], sys.argv[2]
WIDTH, HEIGHT = (int(value) for value in os.environ["SIZE"].split("x"))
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
    """What is mapped: its name, whether it has the keyboard, and its box in the window."""
    desktop = Atspi.get_desktop(0)
    for index in range(desktop.get_child_count()):
        application = desktop.get_child_at_index(index)
        if application is None or "affron" not in (application.get_name() or ""):
            continue
        for node in walk(application):
            try:
                states = node.get_state_set()
                if states.contains(Atspi.StateType.SHOWING):
                    box = Atspi.Component.get_extents(node, Atspi.CoordType.WINDOW)
                    yield node.get_name() or "", states.contains(Atspi.StateType.FOCUSED), (box.x, box.y, box.width, box.height), node.get_role_name()
            except Exception:  # noqa: BLE001
                continue


def box(name):
    return next((at for found, _, at, _ in nodes() if found == name), None)


def focused():
    return next((name for name, has, _, role in nodes() if has and role not in ("frame", "window")), None)


def wait_for(condition, seconds=6.0):
    end = time.time() + seconds
    while time.time() < end:
        if condition():
            return True
        time.sleep(0.1)
    return False


def tab_to(name, limit=250):
    for _ in range(limit):
        if focused() == name:
            return True
        xinput.key("Tab")
    return focused() == name


def inside(item, around):
    """Whether the item's middle is in the list's box, or in the window for a list that has no box of its own."""
    if item is None:
        return False
    x, y, w, h = item
    left, top, wide, high = around
    return left <= x + w / 2 <= left + wide and top <= y + h / 2 <= top + high


def picture(name):
    xinput.capture(os.path.join(OUT, name + ".png"))


def wheel(at, clicks, down=True):
    xinput.move(*at)
    xinput.scroll(clicks, down)
    time.sleep(0.4)


def middle(at):
    return at[0] + at[2] / 2, at[1] + at[3] / 2


def drawn_files():
    around = box("Changed files")
    found = []
    for name, _, at, _ in nodes():
        number = re.fullmatch(r"Modified, src/part/file-(\d\d)\.ts", name)
        if number and inside(at, around):
            found.append(int(number[1]))
    return sorted(set(found))


HEADER = re.compile(r"(?:Modified|Deleted), src/part/file-(\d\d)\.ts, (.+)")


def headers(seen=None):
    """The files' headers in the diff, from its top down: the file, what its name says of it, and where it begins from the diff's top."""
    seen = list(nodes()) if seen is None else seen
    around = next((at for name, _, at, _ in seen if name == "Diff"), None)
    if around is None:
        return []
    found = {(at[1] - around[1], int(one[1]), one[2]) for name, _, at, _ in seen if (one := HEADER.fullmatch(name)) and at[0] + at[2] > around[0] and -2 <= at[1] - around[1] < around[3]}
    return [(number, says, y) for y, number, says in sorted(found)]


def at_the_top(number, says):
    """The file's header is the first thing in the diff. A row is 20.4 px high and AT-SPI gives whole ones, so it may say 1 for less."""
    return any((one, words) == (number, says) and y <= 1 for one, words, y in headers()[:1])


def opened():
    """The file whose lines are at the diff's top; or the last one, when the diff is at its end and it can't come to the top."""
    found = headers()
    if not found:
        return None
    return found[0][0]


def went_to(number, last):
    """The diff is at that file: its header is at the top, or in view with the last file's end."""
    found = headers()
    return any(one == number and (y <= 1 or found[-1][0] == last) for one, _, y in found)


def files_of(last):
    check("the first files are drawn", 1 in drawn_files(), drawn_files())
    around = box("Changed files")
    wheel(middle(around), 40)
    check("the wheel goes to the last file", last in drawn_files(), drawn_files())
    picture(f"end-of-{last}")
    wheel(middle(around), 40, down=False)
    check("and back to the first", 1 in drawn_files(), drawn_files())
    x, y, wide, _ = around
    xinput.click(x + wide / 2, y + 14)
    check("a click on a file gives the list the keyboard", wait_for(lambda: focused() == "Changed files"), focused())
    place = 1
    for _ in range(12):
        xinput.key("Down")
        place += 1
        if not wait_for(lambda: place in drawn_files(), 2):
            check(f"Down keeps file {place} in view", False, drawn_files())
            break
    else:
        check("Down twelve times keeps the chosen file in view", True)
    check("and its diff is shown", wait_for(lambda: went_to(13, last)), headers())
    for key, expected, words in (("Next", 13 + 7, "Page Down goes a page on"), ("Prior", 13, "Page Up goes back"), ("End", last, "End goes to the last"), ("Next", last, "Page Down stays there"), ("Home", 1, "Home goes to the first"), ("Prior", 1, "Page Up stays there")):
        xinput.key(key)
        check(words, wait_for(lambda: went_to(expected, last) and expected in drawn_files(), 3), (headers(), drawn_files()))


def lines_of(number):
    return 1204 if number == 25 else 6 + number * 7 % 40


# Folded, binary, too large and not readable: what stands there in place of lines.
FOLDED = {12: f"folded, {lines_of(12)} lines", 25: "folded, 1,204 lines"}
SAID = {30: "Binary file.", 31: "Too large to show", 33: "These changes can no longer be read."}


def look():
    """What the diff shows: its lines as (file, line), its headers, and whether the header at the top is that of the line under it."""
    seen = list(nodes())
    around = next(at for name, _, at, _ in seen if name == "Diff")
    top, foot = around[1], around[1] + around[3]
    lines = [(int(one[2]), int(one[1]), at[1]) for name, _, at, _ in seen
             if (one := re.search(r"export const line(\d+) = 'of file (\d+)'", name)) and at[1] + at[3] > top + 34 and at[1] < foot]
    said = {number for number, words in SAID.items() for name, _, at, _ in seen if name.startswith(words) and top <= at[1] < foot}
    found = headers(seen)
    first = min(lines, key=lambda line: line[2], default=None)
    named = max((number for number, _, y in found if first is not None and top + y <= first[2]), default=None)
    return {(number, line) for number, line, _ in lines}, found, said, first is None or named == first[0], first


def read_through(how, move, last):
    """From the first line to the last by one kind of step: every line of every file that isn't folded was in view, in its order, and every header said its state."""
    lines, says, said, wrong, tops, before = set(), {}, set(), [], [], None
    for _ in range(600):
        # What is near is read as the view comes: a file that isn't there yet says so, and is there a moment later.
        end = time.time() + 6
        while True:
            shown, found, words, is_named, first = look()
            if time.time() > end or not any("being read" in says_now or "not read yet" in says_now for _, says_now, _ in found):
                break
        if (shown, tuple(found)) == before:
            break
        before = (shown, tuple(found))
        if not is_named:
            wrong.append((first, found))
        lines |= shown
        said |= words
        says.update({number: state for number, state, _ in found})
        tops.append(found[0][0] if found else None)
        move()
    expected = {(number, line) for number in range(1, last + 1) if number not in FOLDED and number not in SAID for line in range(1, lines_of(number) + 1)}
    check(f"{how}: every line of the {last} files is read, from the first to the last", expected <= lines, sorted(expected - lines)[:10])
    check(f"{how}: every file has its header", sorted(says) == list(range(1, last + 1)), sorted(set(range(1, last + 1)) - set(says)))
    check(f"{how}: what is folded says how much", all(says.get(number) == words for number, words in FOLDED.items()), {number: says.get(number) for number in FOLDED})
    check(f"{how}: what has no lines says why", says.get(33) == "couldn't be read" and said >= {30, 31}, (says.get(33), said))
    check(f"{how}: the header at the top is always that of the lines under it", not wrong, wrong[:2])
    check(f"{how}: it never goes back", tops == sorted(tops), tops)
    check(f"{how}: the last line is in view at the end", (last, lines_of(last)) in look()[0], look()[1])


def all_through(last, where):
    at = middle(box("Diff"))
    read_through(f"{where}, the wheel", lambda: wheel(at, 4), last)
    picture(f"long-end-{where.replace(' ', '-')}")
    xinput.click(at[0], box("Diff")[1] + box("Diff")[3] - 6)
    check(f"{where}: Tab reaches the diff", tab_to("Diff"), focused())
    xinput.key("Home")
    check(f"{where}: Home goes to the first line", wait_for(lambda: (1, 1) in look()[0]), look()[1])
    read_through(f"{where}, Page Down", lambda: (xinput.key("Next"), time.sleep(0.25)), last)
    xinput.key("Home")
    wait_for(lambda: (1, 1) in look()[0])
    xinput.key("End")
    check(f"{where}: End goes to the last line", wait_for(lambda: (last, lines_of(last)) in look()[0]), look()[1])


def press_file(number):
    """A press on a file in the list, which is turned until it is there."""
    around = box("Changed files")
    if number not in drawn_files():
        wheel(middle(around), 60, down=False)
    for _ in range(60):
        if number in drawn_files():
            break
        wheel(middle(around), 1)
    row = next(at for name, _, at, _ in nodes() if name == f"Modified, src/part/file-{number}.ts" and inside(at, around))
    xinput.click(*middle(row))


def scenario_long():
    picture("long")
    all_through(40, "This round")

    # A file far away, by a press on it in the list.
    press_file(22)
    check("a press on a file brings its header to the top", wait_for(lambda: at_the_top(22, "open")), headers())

    # Into its lines: its header stays, the wheel goes on over it, and a press on it folds the file.
    diff = box("Diff")
    wheel(middle(diff), 2)
    check("its header stays at the top over its lines", headers()[0] == (22, "open", 0) and (22, 1) not in look()[0], headers())
    picture("long-header")
    before = look()[4]
    wheel((diff[0] + 60, diff[1] + 12), 1)
    after = look()[4]
    check("the wheel goes on over the header", after != before, (before, after))
    xinput.click(diff[0] + 60, diff[1] + 12)
    words = f"folded, {lines_of(22)} lines"
    check("a press on it folds the file, with its header at the top", wait_for(lambda: at_the_top(22, words)), headers())
    check("and the keyboard is the diff's", wait_for(lambda: focused() == "Diff"), focused())
    picture("long-folded")
    xinput.key("space")
    check("Space opens it where it is", wait_for(lambda: at_the_top(22, "open") and (22, 1) in look()[0]), headers())

    # The long file, opened: all of its lines are there.
    xinput.key("space")
    wait_for(lambda: headers()[0][1] == words)
    wheel(middle(box("Diff")), 1)
    press_file(25)
    wait_for(lambda: at_the_top(25, "folded, 1,204 lines"))
    xinput.key("Return")
    check("Enter opens the long file", wait_for(lambda: at_the_top(25, "open") and (25, 5) in look()[0]), headers())
    wheel(middle(box("Diff")), 12)
    first = look()[4]
    check("and it is read on", first is not None and first[0] == 25 and first[1] > 12, first)

    # The same line in the whole window and back, with what was folded.
    line = look()[4]
    xinput.click(*middle(box("Whole window")))
    check("the whole window opens at the same line", wait_for(lambda: box("Back to the thread") is not None and line[:2] in look()[0], 4), (line, look()[4]))
    time.sleep(0.5)
    picture("long-whole")
    xinput.click(*middle(box("Back to the thread")))
    check("and the panel comes back at it", wait_for(lambda: box("Whole window") is not None and look()[4] == line, 4), (line, look()[4]))
    xinput.click(*middle(box("Whole window")))
    wait_for(lambda: box("Back to the thread") is not None)
    press_file(22)
    check("what was folded still is", wait_for(lambda: at_the_top(22, words)), headers())
    xinput.key("space")
    wait_for(lambda: at_the_top(22, "open"))
    press_file(25)
    wait_for(lambda: at_the_top(25, "open"))
    xinput.key("space")
    wait_for(lambda: at_the_top(25, "folded, 1,204 lines"))

    # The whole thread, in the whole window.
    xinput.click(*middle(box("Whole thread")))
    check("the other scope is at the same file", wait_for(lambda: box("Whole thread, selected") is not None and at_the_top(25, "folded, 1,204 lines")), headers())
    press_file(22)
    wait_for(lambda: at_the_top(22, "open"))
    check("Tab reaches the diff", tab_to("Diff"), focused())
    xinput.key("Home")
    wait_for(lambda: (1, 1) in look()[0])
    all_through(45, "Whole thread")


def scenario_files():
    files_of(40)
    # Over the thread the header has more buttons after the scope.
    for _ in range(4):
        xinput.key("Tab", ("Shift",))
        if wait_for(lambda: focused() == "Diff scope", 1):
            break
    check("Shift+Tab goes back to the scope", focused() == "Diff scope", focused())
    xinput.key("Right")
    check("Whole thread lists its files", wait_for(lambda: box("Whole thread, selected") is not None and opened() is not None))
    time.sleep(0.4)
    files_of(45)


def beside(at):
    """The pixels at the right edge of a list, where its bar is drawn."""
    left, top, wide, high = at
    _, _, rows = xinput.pixels()
    return [rows[y][(left + wide - 10) * 3:(left + wide) * 3] for y in range(top + 2, top + high - 2)]


def scenario_bar():
    # From the thread, where neither shows one, to each: what is new at its right edge is the bar.
    for name in ("Changed files", "Diff"):
        at = box(name)
        xinput.move(320, HEIGHT / 2)
        time.sleep(3)
        without = beside(at)
        x, y = middle(at)
        xinput.move(x, y)
        xinput.move(x + 3, y + 3)
        time.sleep(0.5)
        rows = [y for y, (old, new) in enumerate(zip(without, beside(at))) if old != new]
        picture("bar-" + name.replace(" ", "-").lower())
        check(f"{name}: a bar is drawn while the pointer is on it, and it is shorter than the list", 8 < len(rows) < at[3] * 0.9, (len(rows), at))


def to_its_end(first, last, at, around, clicks=60):
    """The wheel brings the last item into view and the first back; Tab does too."""
    check("the first is in view", inside(box(first), around), box(first))
    check("the last isn't", not inside(box(last), around), box(last))
    wheel(at, clicks)
    check("the wheel brings the last into view", inside(box(last), around), box(last))
    picture("end")
    wheel(at, clicks, down=False)
    check("and the first back", inside(box(first), around), box(first))


def scenario_side():
    # The panel's list is between its title and its foot.
    around = (56, 90, 247, HEIGHT - 90 - 38)
    to_its_end("saffron", "Open folder…", (150, HEIGHT / 2), around)


def scenario_agents():
    around = (56, 90, 260, HEIGHT - 90 - 20)
    first = next(name for name, _, _, _ in nodes() if name.startswith("architect"))
    to_its_end(first, "New skill", (150, HEIGHT / 2), around)


def scenario_skill():
    named = [(name, at) for name, _, at, _ in nodes() if "SKILL.md" in name or "part-60" in name]
    first = next(name for name, _ in named if "SKILL.md" in name and name != ".saffron/skills/caveman/SKILL.md")
    last = next(name for name, _ in named if "part-60" in name)
    x, y, w, _ = box(first)
    around = (x, y, w, HEIGHT - y - 20)
    to_its_end(first, last, (x + w / 2, y + 100), around, 120)


def scenario_tabs():
    if WIDTH < 1180:
        # The panel lies over the thread, and over the tabs.
        xinput.key("d", ("Control", "Shift"))
    xinput.key("grave", ("Control",))
    # A tab is under the thread; the same command's row is in it.
    names = lambda: [(name, at) for name, _, at, role in nodes() if "part-" in name and role in ("push button", "button") and "Close" not in name and at[3] < 40]  # noqa: E731
    wait_for(lambda: any("part-16" in name for name, _ in names()), 8)
    floor = max(at[1] for _, at in names())
    tabs = [name for name, at in names() if at[1] == floor]
    check("the drawer has a tab for each command", len(tabs) >= 16, tabs)
    sideways(next(name for name in tabs if "part-01" in name), next(name for name in tabs if "part-16" in name))


def scenario_strip():
    names = [name for name, _, _, _ in nodes()]
    sideways(next(name for name in names if name.startswith("Step 01")), next(name for name in names if name.startswith("Step 16")))


def panel():
    """The files' box: the panel is as wide as it and 17 more, or in the whole window the files alone."""
    return box("Changed files")


def width_is(expected, words):
    ok = wait_for(lambda: panel() is not None and abs(panel()[2] + 17 - expected) <= 1, 3)
    check(words, ok, panel())
    # Nothing in the header is cut or lies on another part.
    header = [box(name) for name in ("Panel view", "Diff scope", "Whole window")]
    left = panel()[0] - 9
    ends = [at[0] + at[2] for at in header]
    apart = all(one == other or one[0] + one[2] <= other[0] or other[0] + other[2] <= one[0] or one[1] + one[3] <= other[1] or other[1] + other[3] <= one[1] for one in header for other in header)
    check(f"at {expected} the header's parts are whole and apart", all(at[0] >= left for at in header) and max(ends) <= left + expected and apart, (left, header))


def scenario_edge():
    if WIDTH < 1180:
        check("a panel over the thread has no edge to take hold of", box("Panel width") is None, box("Panel width"))
        return
    area = WIDTH - 56 - 248
    x, y, w, h = box("Panel width")
    check("the edge is 6 wide and at the panel's left", w == 6 and x == panel()[0] - 9, (x, w, panel()))
    xinput.drag(x + 1, y + 300, x + 1 - 100, y + 300)
    width_is(520, "a drag of 100 to the left makes the panel 100 wider")
    picture("wide")
    x, y, _, _ = box("Panel width")
    xinput.drag(x + 1, y + 300, 330, y + 300)
    width_is(min(640, area - 456), "it goes no further than 640, or what leaves the thread its width")
    x, y, _, _ = box("Panel width")
    xinput.drag(x + 1, y + 300, WIDTH - 20, y + 300)
    width_is(360, "nor under 360")
    picture("narrow")
    check("the edge takes the keyboard", tab_to("Panel width"), focused())
    xinput.key("Left")
    xinput.key("Left")
    width_is(392, "Left makes it wider by 16 a press")
    picture("edge-focus")
    xinput.key("Right")
    width_is(376, "and Right narrower")
    x, y, _, _ = box("Panel width")
    xinput.double_click(x + 1, y + 300)
    width_is(420, "a double click sets it back")


def scenario_whole():
    def is_whole():
        return box("Back to the thread") is not None and box("Reply to the agent") is None

    x, y, w, _ = panel()
    xinput.click(x + w / 2, y + 14)
    xinput.key("End")
    check("the last file is chosen", wait_for(lambda: went_to(40, 40)), headers())
    # The diff somewhere in its middle, by the wheel.
    def first_line():
        around = box("Diff")
        return min((at[1] - around[1], name) for name, _, at, _ in nodes() if "export const line" in name and at[1] >= around[1] + 34)

    wheel(middle(box("Diff")), 5, down=False)
    before, line, chosen = panel(), first_line(), opened()
    xinput.click(*middle(box("Whole window")))
    check("the button fills the window", wait_for(is_whole, 3), None)
    time.sleep(0.4)
    at = panel()
    files = 220 if WIDTH < 1180 else 300
    check(f"the files are {files} wide at the left, to the window's foot", (at[0], at[2]) == (64, files - 17) and at[1] + at[3] > HEIGHT - 60, at)
    check("the side panel makes room", box("Open folder…") is None and box("squirrel-notes") is None)
    check("the same file is at the top, and in view in the list", opened() == chosen and chosen in drawn_files(), (chosen, headers(), drawn_files()))
    check("the keyboard stayed in the panel", focused() in ("Back to the thread", "Changed files"), focused())
    picture("whole")
    xinput.click(*middle(box("Back to the thread")))
    check("and brings it back as it was", wait_for(lambda: panel() == before, 3), (panel(), before))
    check("with its file in view", wait_for(lambda: opened() == chosen and chosen in drawn_files(), 3), (headers(), drawn_files()))
    check("and the diff at its line", wait_for(lambda: first_line()[1] == line[1] and abs(first_line()[0] - line[0]) <= 1, 3), (first_line(), line))
    if WIDTH < 1180:
        # The panel lies on the composer: closed, the key opens both.
        xinput.click(*middle(box("Close the panel")))
        wait_for(lambda: panel() is None)
    composer = next(at for name, _, at, role in nodes() if role in ("text", "entry") and at[1] > 150 and at[2] > 200)
    xinput.click(composer[0] + 20, composer[1] + 10)
    had = focused()
    xinput.key("f", ("Control", "Shift"))
    check("its key fills the window too, and the keyboard goes to the files", wait_for(is_whole, 3) and wait_for(lambda: focused() == "Changed files", 3), focused())
    xinput.key("Up")
    check("where it moves the choice", wait_for(lambda: went_to(chosen - 1, 40), 3), headers())
    xinput.key("Escape")
    check("Escape brings it back", wait_for(lambda: not is_whole() and panel() is not None, 3), panel())
    check("with the keyboard where it was", wait_for(lambda: focused() == had, 3), (focused(), had))
    check("and the file chosen there", went_to(chosen - 1, 40), headers())
    picture("back")


def switch():
    return next((name for name, _, _, _ in nodes() if name.startswith("Show as: ")), None)


def go_round():
    """What has the keyboard on the way round the dialog, once."""
    seen = []
    for _ in range(30):
        xinput.key("Tab")
        time.sleep(0.15)
        name = focused()
        if name in seen:
            break
        seen.append(name)
    return seen


def step_to(words, *held):
    for _ in range(30):
        if words in (focused() or ""):
            return True
        xinput.key("Tab", held)
        time.sleep(0.15)
    return False


def inner(name):
    """The middle of a picture, as bytes: the dialog's text without the switch, the ring or the edges."""
    wide, high = int(WIDTH * 0.5), int(HEIGHT * 0.5)
    return subprocess.run(["ffmpeg", "-loglevel", "error", "-i", os.path.join(OUT, name + ".png"), "-vf", f"crop={wide}:{high}:{(WIDTH - wide) // 2}:{(HEIGHT - high) // 2}",
                           "-f", "rawvideo", "-pix_fmt", "rgb24", "-"], capture_output=True, check=True).stdout


def same(first, second):
    return inner(first) == inner(second)


def scenario_view():
    check("the report opens drawn", wait_for(lambda: switch() == "Show as: Formatted"), switch())
    picture("drawn")
    seen = go_round()
    check("Tab goes round the switch, Close and the links in view", "Show as: Formatted" in seen and "Close" in seen and any("the adapter notes" in (name or "") for name in seen), seen)
    check("Tab reaches a link", step_to("the adapter notes"), focused())
    picture("link-focus")
    xinput.key("Return")
    check("Enter on it asks first", wait_for(lambda: box("Open in browser") is not None), focused())
    picture("asks")
    xinput.key("Escape")
    check("Escape goes back to the file, drawn as it was", wait_for(lambda: switch() == "Show as: Formatted" and box("Open in browser") is None), switch())
    wheel((WIDTH / 2, HEIGHT / 2), 60)
    picture("drawn-end")
    check("the wheel scrolls it", not same("drawn", "drawn-end"))
    seen = go_round()
    check("Tab reaches the links that are in view now", any("adapters" in (name or "") for name in seen), seen)
    check("Shift and Tab go back to the switch", step_to("Show as: ", "Shift"), focused())
    xinput.key("Right")
    check("Right shows the source", wait_for(lambda: switch() == "Show as: Source"), switch())
    time.sleep(0.5)
    picture("source")
    xinput.key("End")
    time.sleep(0.5)
    picture("source-end")
    check("End goes to its end", not same("source", "source-end"))
    view = (WIDTH * 0.1, HEIGHT * 0.1 + 54, WIDTH * 0.8, HEIGHT * 0.8 - 54)
    ends = [at for name, _, at, _ in nodes() if name == "| registry.ts | none |"]
    check("with its last line in view", any(inside(at, view) and at[1] + at[3] <= view[1] + view[3] for at in ends), ends)
    xinput.key("Left")
    time.sleep(0.5)
    picture("drawn-again")
    check("Left shows it drawn again, where it was", switch() == "Show as: Formatted" and same("drawn-end", "drawn-again"), switch())
    named = next((at for name, _, at, _ in nodes() if name.startswith("Source")), None)
    check("Source is there to press", named is not None)
    xinput.click(*middle(named))
    check("a press on it shows the source", wait_for(lambda: switch() == "Show as: Source"), switch())
    time.sleep(0.5)
    picture("source-again")
    check("where that was", same("source-end", "source-again"))
    xinput.key("Escape")
    check("Escape closes the file", wait_for(lambda: switch() is None), switch())


def on_the_card():
    """The keyboard is on the approval card itself: the part with its title, that has its buttons in it."""
    seen = list(nodes())
    card = next((at for _, has, at, role in seen if has and role not in ("frame", "window")), None)
    allow = next((at for name, _, at, _ in seen if name == "Allow once"), None)
    return card is not None and allow is not None and card[2] > 300 and card[1] < allow[1] and allow[1] + allow[3] <= card[1] + card[3] + 1


def composer():
    """What is written in the message box, and where that is."""
    for index in range(Atspi.get_desktop(0).get_child_count()):
        application = Atspi.get_desktop(0).get_child_at_index(index)
        for node in walk(application) if application is not None and "affron" in (application.get_name() or "") else []:
            if node.get_role_name() in ("text", "entry") and node.get_state_set().contains(Atspi.StateType.SHOWING):
                at = Atspi.Component.get_extents(node, Atspi.CoordType.WINDOW)
                if at.y > 150 and at.width > 200:
                    return Atspi.Text.get_text(node, 0, Atspi.Text.get_character_count(node)), (at.x, at.y, at.width, at.height)
    return None, None


def scenario_request():
    check("the bar shows what waits", box("Show it") is not None and box("Allow once") is None, box("Show it"))
    check("its button takes the keyboard", tab_to("Show it"), focused())
    picture("bar")
    xinput.hold("Return", True)
    time.sleep(1.5)
    xinput.hold("Return", False)
    check("it goes to the thread, with the card in view", wait_for(lambda: inside(box("Allow once"), (304, 100, WIDTH - 304, HEIGHT - 100)), 5), box("Allow once"))
    check("Return held answered nothing", box("Allow once") is not None and box("Show it") is None)
    check("the keyboard is on the card, which answers nothing", wait_for(on_the_card, 3), focused())
    picture("card")

    # From the message box, with something written in it: Enter there would be Deny with that as the note.
    x, y, _, _ = composer()[1]
    xinput.click(x + 20, y + 10)
    xinput.text("not yet")
    check("a draft is in the message box", composer()[0] == "not yet", composer())
    xinput.key("f", ("Control", "Shift"))
    check("the whole window is opened by its key", wait_for(lambda: box("Show it") is not None and focused() == "Changed files", 3), focused())
    check("Show it takes the keyboard", tab_to("Show it"), focused())
    xinput.key("Return", pause=0.03)
    xinput.key("Return", pause=0.03)
    check("pressed twice, the keyboard is on the card", wait_for(on_the_card, 3), focused())
    time.sleep(0.5)
    check("and stays there", on_the_card(), focused())
    check("nothing is answered", box("Allow once") is not None, box("Allow once"))
    check("and the draft is still there", composer()[0] == "not yet", composer())
    picture("card-with-draft")

    if WIDTH < 1180:
        # Over the thread the panel closes while a request waits, so the window can't be opened from it.
        return

    # Opened from the panel there is nowhere outside it to go back to. The bar goes with the keyboard on it.
    check("the panel is beside the thread", panel() is not None)
    xinput.click(*middle(box("Whole window")))
    wait_for(lambda: box("Show it") is not None, 3)
    check("Show it takes the keyboard again", tab_to("Show it"), focused())
    xinput.key("Escape")
    check("Escape leaves", wait_for(lambda: box("Show it") is None, 3))
    time.sleep(0.4)
    check("with the keyboard on nothing", focused() is None, focused())
    picture("left")


def scenario_goes():
    check("the bar shows what waits", wait_for(lambda: box("Show it") is not None, 3))
    for _ in range(250):
        if box("Show it") is None:
            break
        xinput.key("Tab")
    check("the request goes once the keyboard is on Show it", box("Show it") is None)
    time.sleep(0.4)
    check("the whole window stays, with the keyboard on the files", box("Back to the thread") is not None and focused() == "Changed files", focused())
    picture("goes")


def turn(at, button, held=None):
    """60 clicks of one wheel button at a place, with a key held if one is named."""
    xinput.move(*at)
    if held:
        xinput.hold(held, True)
    for _ in range(60):
        xinput.button(button, True)
        xinput.button(button, False)
    if held:
        xinput.hold(held, False)
    time.sleep(0.5)


def sideways(first, last):
    """What scrolls only sideways goes to both ends with a wheel's sideways turn (a touchpad's too), and with Shift and the wheel."""
    around = (276, 0, WIDTH - 276, HEIGHT)
    start = box(first) if inside(box(first), around) else box(last)
    at = middle(start)
    for how, back, on, held in (("a sideways turn", 6, 7, None), ("Shift and the wheel", 4, 5, "Shift")):
        turn(at, back, held)
        left = box(first)
        check(f"{how} goes to the first", inside(left, around), left)
        turn(at, on, held)
        check(f"{how} goes to the last", inside(box(last), around) and box(first)[0] < left[0] - 100, (left, box(first), box(last)))
    picture("end")


time.sleep(1.0)
try:
    globals()["scenario_" + SCENARIO]()
except Exception as error:  # noqa: BLE001  what was found so far is still written
    check("the drive ran to its end", False, repr(error))
picture("last")
with open(os.path.join(OUT, "drive.json"), "w", encoding="utf-8") as file:
    json.dump(checks, file, indent=1)
failed = sum(not entry["ok"] for entry in checks)
print(f"{len(checks) - failed} of {len(checks)} checks passed")
sys.exit(1 if failed or not checks else 0)
