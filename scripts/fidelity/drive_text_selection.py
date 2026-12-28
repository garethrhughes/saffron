#!/usr/bin/env python3
"""Selects text across a thread in the real window (feature 0048, docs/design/DELTA-2026-12-27-text-selection.md, "To check"), and looks at what is copied, at the
pixels, and at the primary selection of its own nested session. Run by check-text-selection.sh, never directly.

What it can't see it asks of the app (Gtk4Shell.TextSelection.cs): where each letter is, what a screen reader was told, how the card was answered, how long the
UI thread was away. What must be copied is written out here, from the numbers of the rows, not taken from the app.
"""
import json
import os
import re
import subprocess
import sys
import time

if os.environ.get("SAFFRON_FIDELITY_INNER") != "1":
    sys.exit("drive_text_selection: run this through scripts/fidelity/check-text-selection.sh; it sends synthetic input")

import xinput  # noqa: E402

OUT, THEME, LONG = sys.argv[1], sys.argv[2], sys.argv[3] == "long"
ROWS = 4992 if LONG else 320
TOKENS = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "docs", "design", "tokens.css")
MARK = "what was there before"
# With all of a thread selected or copied, the UI thread never does one thing for longer than this: a frame or two are missed at most. A Debug build on a busy machine is
# well under it (about 25 ms); making views for rows nobody sees took 130 to 170 (feature 0048, "Measured").
LONGEST_TURN = 100
asked = 0
away = 0
failures = 0


def check(name, ok, detail=""):
    global failures
    failures += 0 if ok else 1
    print(("ok   " if ok else "FAIL ") + name + (f": {str(detail)[:600]}" if detail != "" and not ok else ""), flush=True)


def ask(what="where"):
    global asked, away
    path = os.path.join(OUT, f"ask.{asked}")
    with open(path + ".new", "w", encoding="utf-8") as file:
        file.write(what)
    os.rename(path + ".new", path)
    told = os.path.join(OUT, f"told.{asked}")
    asked += 1
    end = time.time() + 60
    while not os.path.exists(told):
        if time.time() > end:
            sys.exit("FAILED: the app doesn't answer")
        time.sleep(0.01)
    with open(told, encoding="utf-8") as file:
        answer = json.load(file)
    away = max(away, answer["away"])
    return answer


def wait_for(condition, seconds=20.0):
    """The app's answer once `condition` holds of it, or the last one."""
    end = time.time() + seconds
    while True:
        told = ask()
        if condition(told) or time.time() > end:
            return told
        time.sleep(0.05)


def still(seconds=20.0):
    """The app's answer once nothing moves any more."""
    end = time.time() + seconds
    before = ask()
    while time.time() < end:
        time.sleep(0.12)
        now = ask()
        if now["scroll"] == before["scroll"] and now["extent"] == before["extent"] and [t["box"] for t in now["texts"]] == [t["box"] for t in before["texts"]]:
            return now
        before = now
    return before


def clip(text, selection="clipboard"):
    subprocess.run(["xclip", "-selection", selection, "-in"], input=text.encode(), check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    # xclip is back before the text is its own: on a busy machine it then took the clipboard after the app had copied.
    end = time.time() + 20
    while clipped(selection) != text:
        if time.time() > end:
            sys.exit(f"drive_text_selection: xclip never had the {selection} selection")
        time.sleep(0.02)


def clipped(selection="clipboard"):
    try:
        return subprocess.run(["xclip", "-selection", selection, "-out"], capture_output=True, timeout=20, check=False).stdout.decode()
    except subprocess.TimeoutExpired:
        return None


def copied():
    """What is on the clipboard after Ctrl+C: the mark when that leaves it alone, and nothing when it empties it."""
    clip(MARK)
    xinput.key("c", ("Control",))
    end = time.time() + 3
    while time.time() < end:
        text = clipped()
        # Nothing at all is the moment between two owners.
        if text and text != MARK:
            return text
        time.sleep(0.05)
    return clipped()


def label(told, text):
    """The label with this text, or else the first that has it in its own."""
    return next((t for t in told["texts"] if t["text"] == text), None) or next(t for t in told["texts"] if text in t["text"])


def at(told, text, inside=None, offset=0):
    """The point of the window at the place before a letter: the first of `inside` in the label that holds `text`, `offset` letters on."""
    one = label(told, text)
    letter = one["text"].index(inside if inside is not None else text) + offset
    # .NET counts UTF-16 units.
    letter = len(one["text"][:letter].encode("utf-16-le")) // 2
    x, y, high = one["places"][letter]
    return one["box"][0] + x, one["box"][1] + y + high / 2


def bring(*texts):
    """Turns the wheel until the labels with these texts are in view, and all of the app's answer once they are."""
    for _ in range(120):
        told = still()
        top, bottom = told["list"][1], told["list"][1] + told["list"][3]
        boxes = [next((t["box"] for t in told["texts"] if text in t["text"]), None) for text in texts]
        if all(box is not None and box[1] >= top + 2 and box[1] + box[3] <= bottom - 2 for box in boxes):
            return told
        # Beside the rows: over an opened output the wheel is its own.
        xinput.move(told["list"][0] + 8, (top + bottom) / 2)
        xinput.scroll(1, down=boxes[0] is not None and boxes[0][1] >= top + 2)
    sys.exit(f"FAILED: {texts} never came into view")


def middle(box):
    return box[0] + box[2] / 2, box[1] + box[3] / 2


def drag(start, *points, held=None):
    xinput.move(*start)
    xinput.button(1, True)
    # GTK takes the way from the first point: past 8 px at once, as a hand does it in steps.
    x, y = start
    for to in points:
        for step in range(1, 9):
            xinput.move(x + (to[0] - x) * step / 8, y + (to[1] - y) * step / 8, 0.015)
        x, y = to
    if held is not None:
        held()
    xinput.button(1, False)
    time.sleep(0.25)


def until(condition):
    """Holds the button until the app says so."""
    def holds():
        wait_for(condition, 90)
        time.sleep(0.3)
    return holds


def numbered(number):
    n = f"{number:04}"
    return f"Question {n}?\n\nAnswer {n} is one line.\n\nGrep  look-{n}  done\nBash  list-{n}  done\n  found-{n}"


GROUPS = ROWS // 4
KINDS = """Two lines
of a message.

Kinds of text

Before the provider guide and npm test after.

An emoji \U0001F469\u200D\U0001F469\u200D\U0001F467 joined, e\u0301 combined, שלום עולם to the left, 日本語 wide.

- a first item
  - an inner one
2. a numbered one

const one = 1;
const two = 2;

Suite\tTests
core\t214
ui\t91

Bash  seq 60 | sed s/^/line-/  done
  line-60
Read  src/core/session.ts  done
Bash  printf canary  done
  canary-7f3a

The last words of it."""
WHOLE = "\n\n".join([numbered(n) for n in range(1, GROUPS + 1)] + [KINDS])


def difference(got, expected):
    if got is None:
        return "nothing"
    at_ = next((i for i, (a, b) in enumerate(zip(got, expected)) if a != b), min(len(got), len(expected)))
    return f"{len(got)} for {len(expected)} characters; at {at_}: {got[max(0, at_ - 40):at_ + 60]!r} for {expected[max(0, at_ - 40):at_ + 60]!r}"


def same(name, got, expected):
    check(name, got == expected, difference(got, expected))


def names(told):
    return [entry["name"] for entry in told["menu"]]


def opens_menu(press):
    """What the menu is once `press` has opened it, with the keyboard in it."""
    press()
    told = wait_for(lambda t: any(entry["keys"] for entry in t["menu"]), 5)
    # It gets its place and the keyboard in one turn, and is laid out there in the next frame.
    end = time.time() + 5
    while time.time() < end:
        time.sleep(0.1)
        now = ask()
        if now["ids"].get("menu:Text") == told["ids"].get("menu:Text"):
            break
        told = now
    return told


def closes_menu(name):
    """Escape, and whether that closed the menu alone."""
    xinput.key("Escape")
    told = wait_for(lambda t: not t["menu"], 5)
    check(name, not told["menu"], names(told))
    return told


def chosen(told, name):
    """What pressing this entry of the open menu puts on the clipboard, and what a screen reader heard of it."""
    clip(MARK)
    heard = len(told["heard"])
    xinput.click(*middle(next(entry["box"] for entry in told["menu"] if entry["name"].startswith(name))))
    told = wait_for(lambda t: len(t["heard"]) > heard, 10)
    return clipped(), told["heard"][heard:]


def picture(name):
    xinput.capture(os.path.join(OUT, name + ".png"))


# ---- Ctrl+A: everything, with what isn't loaded yet (AC-9) ----

told = still()
clip(MARK, "primary")
xinput.click(*middle(told["ids"]["header:thread"]))
ask()
away = 0
began = time.time()
xinput.key("a", ("Control",), pause=0)
told = wait_for(lambda t: any("selected" in said for said in t["heard"]), 60)
took = time.time() - began
words = len(WHOLE.split())
check("Ctrl+A says how much is selected", told["heard"][-1:] == [f"{words:,} words selected"], (told["heard"], words))
print(f"     Ctrl+A in {ROWS + 6} items: {took * 1000:.0f} ms until it was said, the UI thread away {away} ms at most", flush=True)
check(f"no turn of the UI thread is longer than {LONGEST_TURN} ms as everything is selected", away <= LONGEST_TURN, away)
check("Ctrl+A leaves the primary selection alone", clipped("primary") == MARK, clipped("primary"))
picture("all")
clip(MARK)
ask()
away = 0
began = time.time()
xinput.key("c", ("Control",), pause=0)
told = wait_for(lambda t: any("Copied" in said for said in t["heard"]), 60)
took = time.time() - began
got = clipped()
print(f"     Ctrl+C of it, {len(WHOLE):,} characters: {took * 1000:.0f} ms until it was said, the UI thread away {away} ms at most", flush=True)
check("nor as it is copied", away <= LONGEST_TURN, away)
same("Ctrl+A and Ctrl+C copy the whole thread, nothing missing and nothing twice", got, WHOLE)
check("the notice says it is more than the screen shows", "notice:copied" in told["ids"] and told["heard"][-1].startswith(f"Copied {WHOLE.count(chr(10)) + 1:,} lines, more than"), told["heard"][-1:])
picture("copied")
xinput.key("Escape")
check("Escape lets go of it", all(t["length"] == 0 for t in ask()["texts"]))
if LONG:
    print("FAILED" if failures else "all of it holds", flush=True)
    sys.exit(1 if failures else 0)

# ---- Drags: letter to letter, down and up, from a link and from a row (AC-1, AC-2, AC-3, AC-8) ----

told = bring("Before the", "An emoji", "Tests")
from_, to = at(told, "Before the", "provider"), at(told, "Before the", "npm", 3)
drag(from_, to)
told = ask()
check("a drag that begins on a link opens nothing", told["ids"].get("dialog") is None, "a dialog")
same("what was dragged over is on the primary selection", clipped("primary"), "provider guide and npm")
check("a screen reader is told how much", told["heard"][-1] == "4 words selected", told["heard"][-1:])
same("and Ctrl+C copies it", copied(), "provider guide and npm")
check("with nothing out of view it only says Copied", ask()["heard"][-1] == "Copied", ask()["heard"][-1:])

drag(at(told, "An emoji", "joined"), at(told, "Tests", "Tests", 5))
part = KINDS[KINDS.index("joined"):KINDS.index("Tests") + 5]
same("a drag down over list, code and into a table", copied(), part)
drag(at(told, "Tests", "Tests", 5), at(told, "An emoji", "joined"))
same("the same drag made upwards", copied(), part)
for what, word in (("a joined emoji", "\U0001F469\u200D\U0001F469\u200D\U0001F467"), ("a combined letter", "e\u0301 comb"), ("right-to-left words", "שלום עולם"), ("wide letters", "日本語")):
    drag(at(told, "An emoji", word), at(told, "An emoji", word, len(word)))
    same(f"{what} from its first letter to after its last", copied(), word)

told = bring("seq 60", "printf canary")
drag(at(told, "seq 60", "60"), at(told, "printf canary", "canary"))
told = still()
same("a drag that begins on a command's row", copied(), "60 | sed s/^/line-/  done\n  line-60\nRead  src/core/session.ts  done\nBash  printf ")
check("and the row stays closed", not any(t["text"] == "line-1" for t in told["texts"]))

# ---- The pixels (AC-10): the accent at 28% over what is behind, in the text's boxes only, and one ink ----

roles = {}
for block, body in re.findall(r"([^{}]*)\{([^{}]*)\}", re.sub(r"/\*.*?\*/", "", open(TOKENS, encoding="utf-8").read(), flags=re.S)):
    if block.strip() == (".dr" if THEME == "dark" else f'.dr[data-theme="{THEME}"]'):
        roles.update({name: value.strip() for name, value in re.findall(r"--([\w-]+):\s*([^;]+);", body)})
rgb = lambda value: tuple(int(value.lstrip("#")[i:i + 2], 16) for i in (0, 2, 4))  # noqa: E731
accent, ink = rgb(roles["accent"]), rgb(roles["title-ink"])
xinput.move(5, 5)
told = still()
width, height, lines = xinput.pixels()
pixel = lambda x, y: tuple(lines[int(y)][int(x) * 3:int(x) * 3 + 3])  # noqa: E731
near = lambda one, other, by: all(abs(a - b) <= by for a, b in zip(one, other))  # noqa: E731
row = label(told, "seq 60")
x0, y0, high = row["places"][4]
first, last = row["box"][0] + x0, row["box"][0] + row["places"][len(row["text"])][0]
top = row["box"][1] + y0
behind = pixel(row["box"][0] + 1, top - 2)
washed = tuple(round(b + (a - b) * 0.28) for a, b in zip(accent, behind))
inside = [pixel(x, y) for x in range(int(first) + 1, int(last) - 1) for y in range(int(top) + 1, int(top + high) - 1)]
share = sum(near(one, washed, 2) for one in inside) / len(inside)
check("behind the letters it is the accent at 28%", share > 0.5, (share, washed, max(set(inside), key=inside.count)))
check("the selected letters are in title-ink", any(near(one, ink, 12) for one in inside), ink)
beside = [pixel(x, y) for x in [*range(int(row["box"][0]), int(first) - 1), *range(int(last) + 2, int(last) + 60)] for y in range(int(top) + 1, int(top + high) - 1)]
check("before the first letter and after the last there is nothing of it", not any(near(one, washed, 2) for one in beside), washed)
picture("rows")

# ---- Presses (AC-2) ----

told = bring("Before the")
xinput.click(*at(told, "Before the", "after"))
check("a press on text lets go", all(t["length"] == 0 for t in ask()["texts"]))
check("and takes it from the primary selection", clipped("primary") == "", clipped("primary"))
clip("another program's", "primary")
same("with nothing selected Ctrl+C leaves the clipboard alone", copied(), MARK)

told = bring("seq 60", "session.ts")
xinput.double_click(*at(told, "session.ts", "core", 2))
same("a double press takes a word, in Geist Mono a whole path", copied(), "src/core/session.ts")
time.sleep(0.6)
xinput.double_click(*at(told, "seq 60", "60", 1))
told = still()
same("and one on a command's row a word of it", copied(), "60")
check("and leaves the command's row closed", not any(t["text"] == "line-1" for t in told["texts"]))
told = bring("Before the", "An emoji")
xinput.move(*at(told, "Before the", "after", 2))
for _ in range(3):
    xinput.button(1, True)
    xinput.button(1, False)
time.sleep(0.3)
same("a triple press takes the paragraph", copied(), "Before the provider guide and npm test after.")

time.sleep(0.6)
drag(at(told, "Before the", "Before"), at(told, "Before the", "the"))
xinput.hold("Shift", True)
xinput.click(*at(told, "An emoji", "joined"))
xinput.hold("Shift", False)
same("Shift with a press moves the nearer end", copied(), "Before the provider guide and npm test after.\n\nAn emoji \U0001F469\u200D\U0001F469\u200D\U0001F467 ")
xinput.key("Right", ("Shift",))
xinput.key("Right", ("Shift",))
time.sleep(0.2)
same("Shift with an arrow moves it on by a letter", (copied() or "")[-3:], " jo")
same("and the primary selection has it once Shift is up", (clipped("primary") or "")[-3:], " jo")

# ---- A press that ends without a release (AC-6): the window loses the keyboard under it ----

time.sleep(0.6)
told = bring("Before the", "An emoji")
clip(MARK, "primary")
seen = at(told, "Before the", "guide")


def leaves():
    xinput.unfocus()
    time.sleep(0.4)
    xinput.move(*at(told, "Before the", "after"))
    time.sleep(0.2)


drag(at(told, "Before the", "Before"), seen, held=leaves)
now = ask()
check("a drag is over as the window loses the keyboard, and what moves after it is nobody's", label(now, "Before the")["length"] == len("Before the provider "), label(now, "Before the")["length"])
check("and what it had isn't put on the primary selection", clipped("primary") in ("", MARK), clipped("primary"))
xinput.click(*middle(now["ids"]["header:thread"]))
xinput.key("Escape")
told = bring("seq 60")
on = at(told, "seq 60", "sed")
xinput.move(*on)
xinput.button(1, True)
xinput.unfocus()
time.sleep(0.4)
xinput.button(1, False)
time.sleep(0.3)
told = still()
check("a press on a command's row that ended so doesn't open it", not any(t["text"] == "line-1" for t in told["texts"]))
xinput.click(*middle(told["ids"]["header:thread"]))
told = bring("Before the", "An emoji")
drag(at(told, "Before the", "after"), at(told, "An emoji", "joined", 2))

# ---- The message box (the delta: a press there keeps the thread's selection until something in the box is selected) ----

told = ask()
xinput.click(*middle(told["ids"]["input:#dr-msg"]))
same("a press in the message box keeps it", (copied() or "")[-3:], " jo")
xinput.text("abc")
xinput.key("a", ("Control",))
told = wait_for(lambda t: all(one["length"] == 0 for one in t["texts"]), 5)
check("what is selected there lets go of the thread's", all(t["length"] == 0 for t in told["texts"]))
same("and is what Ctrl+C copies", copied(), "abc")
xinput.key("BackSpace")

# ---- A press is still a press: a link asks, a row opens; a drag in the opened output stays in it (AC-2, AC-4d) ----

told = bring("Before the")
xinput.click(*at(told, "Before the", "provider", 3))
told = wait_for(lambda t: "dialog" in t["ids"], 5)
check("a press on a link asks", "dialog" in told["ids"])
xinput.key("Escape")
wait_for(lambda t: "dialog" not in t["ids"], 5)
told = bring("seq 60")
xinput.click(*at(told, "seq 60", "sed"))
told = wait_for(lambda t: any(one["text"].startswith("line-") and one["text"] != "line-60" for one in t["texts"]), 10)
told = still()
shown = [t for t in told["texts"] if re.fullmatch(r"line-\d+", t["text"])]
check("a press on a command's row opens it", len(shown) > 3, [t["text"] for t in told["texts"]])
picture("opened")
told = bring("seq 60")
# The box is 320 high: all of it has to be above where the pointer can go.
while label(told, "seq 60")["box"][1] > told["list"][1] + 160 and told["scroll"] + told["list"][3] < told["extent"] - 1:
    was = told["scroll"]
    xinput.move(told["list"][0] + 8, told["list"][1] + 100)
    xinput.scroll(1)
    told = still()
    if told["scroll"] == was:
        break
third = at(told, "line-3", "line-3")
bottom = label(told, "seq 60")["box"][1] + 360
drag(third, (third[0] + 200, third[1] + 60), (third[0] + 300, min(bottom + 40, xinput.height() - 4)), held=until(lambda t: any(one["text"] == "line-60" and one["length"] == 7 and one["box"][1] > third[1] for one in t["texts"])))
same("a drag that begins in an opened output stays in it and scrolls it", copied(), "\n".join(f"line-{n}" for n in range(3, 61)))
picture("scrolled")
xinput.key("Escape")
told = still()

# ---- Down over the whole thread and up again, the thread scrolling by itself (AC-3, AC-5) ----

xinput.move(told["list"][0] + 8, told["list"][1] + 100)
xinput.scroll(60)
told = bring("The last words")
end = at(told, "The last words", "The last words of it.", 21)
x, y, w, h = told["list"]


opened = WHOLE.replace("\n  line-60", "\n  line-60" + "".join(f"\n  line-{n}" for n in range(1, 61)))
drag(end, (end[0], y + 40), (x + 30, y - 60), held=until(lambda t: t["scroll"] <= 60 and any("Question 0001?" in one["text"] for one in t["texts"])))
got = copied()
same("a drag up over every row, loading the older ones, through the opened output", got, opened[opened.index("Question 0001?"):] if got and got.startswith("Q") else opened)
picture("top")
xinput.key("Escape")
told = still()
start = at(told, "Answer 0001", "one")
drag(start, (start[0], y + h - 40), (x + w / 2, y + h + 60), held=until(lambda t: t["scroll"] + t["list"][3] >= t["extent"] - 200 and any("The last words" in one["text"] for one in t["texts"])))
got = copied()
same("a drag down over every row", got, opened[opened.index("one line."):])
xinput.key("Escape")

# ---- The menu (part 2): what opens it, what it copies, and the keys (AC-4a, AC-4c, AC-4e to AC-4g, AC-6b to AC-6e, AC-8b) ----

told = bring("Before the", "An emoji")
clip(MARK, "primary")
on = at(told, "Before the", "after", 2)
told = opens_menu(lambda: xinput.click(*on, 3))
check("a right press on a reply opens its menu", names(told) == ["Copy reply", "Copy reply as Markdown", "Select all"], names(told))
check("with the keyboard on its first entry", told["menu"] and told["menu"][0]["keys"])
box = told["ids"].get("menu:Text", [0, 0, 0, 0])
check("its corner is where the press was", abs(box[0] - on[0]) <= 1 and abs(box[1] - on[1]) <= 1, (box, on))
picture("menu-reply")
xinput.key("Down")
check("Down goes on to the next", ask()["menu"][1]["keys"])
xinput.key("Up")
check("and Up back", ask()["menu"][0]["keys"])
was = told["scroll"]
told = closes_menu("Escape closes it")
time.sleep(0.3)
check("and the thread stays where it was, wherever the keyboard goes back to", ask()["scroll"] == was, (was, ask()["scroll"]))
got, heard = chosen(opens_menu(lambda: xinput.click(*on, 3)), "Copy reply")
reply = KINDS[KINDS.index("Kinds of text"):KINDS.index("\n\nBash  seq 60")]
same("Copy reply is all of the reply", got, reply)
got, heard = chosen(opens_menu(lambda: xinput.click(*on, 3)), "Copy reply as Markdown")
same("Copy reply as Markdown", got, """## Kinds of text

Before [the provider guide](https://docs.example.com/guide) and `npm test` after.

An emoji \U0001F469\u200D\U0001F469\u200D\U0001F467 joined, e\u0301 combined, שלום עולם to the left, 日本語 wide.

- a first item
  - an inner one
2. a numbered one

```ts
const one = 1;
const two = 2;
```

| Suite | Tests |
| :--- | ---: |
| `core` | 214 |
| ui | 91 |""")
link = at(told, "Before the", "provider", 3)
told = opens_menu(lambda: xinput.click(*link, 3))
check("a right press on a link opens the menu and asks nothing", names(told)[:1] == ["Copy reply"] and "dialog" not in told["ids"], names(told))
told = ask()
xinput.click(*link)
told = wait_for(lambda t: not t["menu"], 5)
time.sleep(0.3)
told = ask()
check("a press beside it closes it and presses nothing under it", not told["menu"] and "dialog" not in told["ids"], names(told))
opens_menu(lambda: xinput.click(*link, 3))
xinput.click(link[0] - 40, link[1], 3)
told = wait_for(lambda t: not t["menu"], 5)
check("so does a right press", not told["menu"], names(told))
check("none of it is on the primary selection", clipped("primary") == MARK, clipped("primary"))

time.sleep(0.6)
drag(at(told, "Before the", "Before"), at(told, "Before the", "guide", 5))
clip(MARK, "primary")
told = opens_menu(lambda: xinput.click(*link, 3))
check("on the selection it is the selection's", names(told) == ["Copy", "Copy as Markdown", "Select all"], names(told))
check("which stays", label(told, "Before the")["length"] == len("Before the provider guide"))
picture("menu-selection")
got, heard = chosen(told, "Copy as Markdown")
same("a part of a paragraph is copied as text", got, "Before the provider guide")
told = opens_menu(lambda: xinput.click(*link, 3))
told = closes_menu("Escape closes this one too")
check("and leaves the selection", label(told, "Before the")["length"] > 0)
opens_menu(lambda: xinput.click(*link, 3))
xinput.hold("Escape", True)
time.sleep(1.2)
xinput.hold("Escape", False)
told = ask()
check("a held Escape does nothing more", not told["menu"] and label(told, "Before the")["length"] > 0, names(told))
for keys in (("Menu", ()), ("F10", ("Shift",))):
    told = opens_menu(lambda: xinput.key(*keys))
    check(f"{keys[0]} opens it for the selection", names(told)[:1] == ["Copy"], names(told))
    clip(MARK)
    heard = len(told["heard"])
    xinput.key("Return")
    wait_for(lambda t: len(t["heard"]) > heard, 5)
    same("and Enter chooses the first", clipped(), "Before the provider guide")
told = opens_menu(lambda: xinput.click(*on, 3))
check("beside the selection it lets go of it", names(told)[:1] == ["Copy reply"] and label(told, "Before the")["length"] == 0, names(told))
closes_menu("and Escape closes that")

told = bring("seq 60")
told = opens_menu(lambda: xinput.click(*at(told, "seq 60", "sed"), 3))
check("a command has its own", names(told) == ["Copy command", "Copy output", "Select all"], names(told))
got, heard = chosen(told, "Copy command")
same("Copy command is the command", got, "seq 60 | sed s/^/line-/")
opened_before = any(t["text"] == "line-1" for t in ask()["texts"])
got, heard = chosen(opens_menu(lambda: xinput.click(*at(told, "seq 60", "sed"), 3)), "Copy output")
same("Copy output is what the opened row shows", got, "\n".join(f"line-{n}" for n in range(1, 61)))
check("and opens or closes nothing", any(t["text"] == "line-1" for t in ask()["texts"]) == opened_before)
# Enter held on an entry goes on repeating as the keyboard is back on the row's button, which it was not pressed for.
is_open = lambda t: any(one["text"] == "line-1" for one in t["texts"])  # noqa: E731
xinput.click(*at(told, "seq 60", "sed"))
time.sleep(0.8)
told = bring("seq 60")
before_ = is_open(told)
told = opens_menu(lambda: xinput.key("Menu"))
check("the Menu key opens the menu of the row with the keyboard", names(told)[:1] == ["Copy command"], names(told))
xinput.hold("Return", True)
states = []
held_since = time.time()
while time.time() < held_since + 2:
    states.append(is_open(ask()))
    time.sleep(0.05)
xinput.hold("Return", False)
time.sleep(0.4)
states.append(is_open(ask()))
check("a held Enter that chose an entry neither opens nor closes the row", set(states) == {before_}, (before_, [one for i, one in enumerate(states) if i == 0 or states[i - 1] != one]))
check("and the menu has gone", not ask()["menu"])
xinput.key("Return")
told = wait_for(lambda t: is_open(t) != before_, 5)
check("a new press of Enter does", is_open(told) != before_)
# What isn't on the screen is looked for upwards: from the end.
xinput.move(told["list"][0] + 8, told["list"][1] + 100)
xinput.scroll(60)
told = bring("printf canary")
got, heard = chosen(opens_menu(lambda: xinput.click(*at(told, "printf canary", "printf"), 3)), "Copy command")
same("a command of two lines is copied as it was approved", got, "printf canary\nprintf '\\u{202E}'")
check("with what the row doesn't say of it", heard[-1:] == ["Copied 2 lines, more than the row shows. It holds codes for hidden characters, so it isn't the command as it ran."], heard)
xinput.move(5, 5)
picture("menu-notice")
told = ask()
xinput.click(*middle(told["ids"]["header:thread"]))
xinput.move(told["list"][0] + 8, told["list"][1] + 100)
xinput.scroll(60)

# ---- While a reply streams (AC-5) ----

told = still()
start = at(told, "The last words", "words")
ask("grow")


def grows():
    for _ in range(30):
        ask("grow")
        time.sleep(0.02)


told = still()
start = at(told, "The last words", "words")
drag(start, at(told, "piece-000", "piece-000", 5), held=grows)
same("while a reply streams the ends stay on their letters", copied(), "words of it.\n\npiece")
told = wait_for(lambda t: any("piece-030" in one["text"] for one in t["texts"]), 10)
check("and the reply is shown to its end", any("piece-030" in one["text"] for one in told["texts"]))

# ---- A card (AC-6, AC-6a) ----

ask("wait")
told = still()
allow = next((box for name, box in told["ids"].items() if name.startswith("button:Allow")), None)
check("the card is in view", allow is not None, list(told["ids"]))
drag(at(told, "piece-000", "piece-000"), middle(allow))
told = ask()
check("a drag that ends on a card's button doesn't press it", told["answers"] == 0, told["answers"])
check("and selected the text before it", any(t["length"] > 0 for t in told["texts"]))
picture("card")
xinput.key("Escape")
told = ask()
check("Escape lets go of the selection and leaves the card", told["answers"] == 0 and all(t["length"] == 0 for t in told["texts"]), told["answers"])
drag(middle(allow), at(told, "piece-000", "piece-000"))
told = ask()
check("a drag that begins on the button selects nothing and presses nothing", told["answers"] == 0 and all(t["length"] == 0 for t in told["texts"]), told["answers"])
# The drag above began on the button, which has the keyboard since.
xinput.click(*middle(told["ids"]["input:#dr-msg"]))
had = ask()["keys"]
told = opens_menu(lambda: xinput.click(*at(told, "piece-000", "piece-000", 3), 3))
check("the menu opens over a card", names(told)[:1] == ["Copy reply"], names(told))
picture("menu-card")
xinput.click(*middle(allow))
time.sleep(0.6)
told = ask()
check("a press on the card's button under it closes it and answers nothing", told["answers"] == 0 and not told["menu"], (told["answers"], names(told)))
check("the keyboard is back in the message box and on no button of the card", told["keys"] == had and not told["cardHasKeys"], (had, told["keys"]))
xinput.click(*middle(allow), 3)
time.sleep(0.4)
told = ask()
check("a right press on the card opens nothing and presses nothing", told["answers"] == 0 and not told["menu"] and not told["cardHasKeys"], (told["answers"], names(told)))
on = at(told, "npm install", "install")
told = opens_menu(lambda: xinput.click(*on, 3))
check("a command that waits has its entries dimmed, with why", names(told) == ["Copy command, The command hasn't run.", "Copy output, The command hasn't run.", "Select all"], names(told))
box = told["ids"]["menu:Text"]
check("its corner is where the press was, with two lines to an entry too", abs(box[0] - on[0]) <= 1 and (abs(box[1] - on[1]) <= 1 or box[1] + box[3] > xinput.height() - 8), (box, on))
picture("menu-dimmed")
clip(MARK)
xinput.click(*middle(told["menu"][0]["box"]))
time.sleep(0.4)
told = ask()
check("pressed, one says why, copies nothing and leaves the menu", told["heard"][-1:] == ["The command hasn't run."] and clipped() == MARK and len(told["menu"]) == 3, told["heard"][-1:])
closes_menu("Escape closes the menu")
check("and denies nothing", ask()["answers"] == 0)

# A button that allows can have the keyboard while the thread is somewhere else: Enter on it only shows the card (infosec L-1).
xinput.click(*middle(ask()["ids"]["input:#dr-msg"]))
for _ in range(20):
    xinput.key("Tab", ("Shift",))
    told = ask()
    if (told["button"] or "").startswith("Allow once"):
        break
check("Shift+Tab reaches Allow once", (told["button"] or "").startswith("Allow once"), told["button"])
xinput.move(told["list"][0] + 8, told["list"][1] + 60)
xinput.scroll(15, down=False)
told = still()
shows = lambda t: "button:Allow once" in t["ids"] and t["ids"]["button:Allow once"][1] < t["list"][1] + t["list"][3] and t["ids"]["button:Allow once"][1] >= t["list"][1]  # noqa: E731
check("the card is scrolled out of view, and its button has the keyboard", not shows(told) and (told["button"] or "").startswith("Allow once"), (told["button"], told["ids"].get("button:Allow once")))
time.sleep(0.6)
xinput.key("Return")
told = wait_for(shows, 5)
time.sleep(0.4)
told = still()
check("Enter there shows the card and answers nothing", shows(told) and told["answers"] == 0, (told["answers"], told["ids"].get("button:Allow once")))
picture("card-shown")
time.sleep(0.8)
xinput.key("Return")
told = wait_for(lambda t: t["answers"] == 1, 5)
check("and Enter once it has been there for a while allows", told["answers"] == 1, told["answers"])

print("FAILED" if failures else "all of it holds", flush=True)
sys.exit(1 if failures else 0)
