#!/usr/bin/env python3
"""Selects with the keyboard alone in the real window (feature 0047, round H): Shift with an arrow on a paragraph that has the keyboard (DQ-467), Tab after a press on text
(DQ-468), and one height for all that is selected in a call's line (DQ-466). Run by check-text-selection.sh, never directly.
"""
import os
import sys
import time

if os.environ.get("SAFFRON_FIDELITY_INNER") != "1":
    sys.exit("drive_key_selection: run this through scripts/fidelity/check-text-selection.sh; it sends synthetic input")

import selection_drive as drive  # noqa: E402
import xinput  # noqa: E402
from selection_drive import ask, at, bring, check, copied, drag, label, middle, picture, same, still  # noqa: E402

PARAGRAPH = "Before the provider guide and npm test after."


def selected(told):
    return [(t["text"], t["from"], t["length"]) for t in told["texts"] if t["length"] > 0]


def has_the_keys(told, text):
    """Whether what has the keyboard is the label with this text."""
    box, holder = label(told, text)["box"], told.get("keysBox")
    return holder is not None and all(abs(a - b) <= 1 for a, b in zip(box, holder))


# ---- Tab after a press (DQ-468) ----

told = still()
xinput.click(*middle(told["ids"]["input:#dr-msg"]))
told = bring("Before the", "An emoji", "Tests")
xinput.click(*at(told, "An emoji", "joined"))
time.sleep(0.6)
xinput.key("Tab")
told = still()
after = told.get("keysBox")
check("Tab goes to the first stop after the text that was pressed", after is not None and label(told, "An emoji")["box"][1] < after[1] < told["ids"]["input:#dr-msg"][1], (told["keys"], after))
picture("tab")
xinput.click(*at(told, "An emoji", "joined"))
time.sleep(0.6)
xinput.key("Tab", ("Shift",))
told = still()
before = told.get("keysBox")
check("and Shift+Tab to the one before it", before is not None and before[1] < label(told, "An emoji")["box"][1] and before[1] >= label(told, "Before the")["box"][1] - 1, (told["keys"], before))

# ---- Shift with an arrow, on a paragraph that has the keyboard (DQ-467) ----

for _ in range(4):
    if has_the_keys(told, "Before the"):
        break
    xinput.key("Tab", ("Shift",))
    told = still()
check("the paragraph has the keyboard", has_the_keys(told, "Before the"), (told["keys"], told.get("keysBox"), label(told, "Before the")["box"]))
check("and nothing is selected yet", selected(told) == [], selected(told))
for key in ("Left", "Up"):
    xinput.key(key, ("Shift",))
    check(f"Shift+{key} does nothing there", selected(ask()) == [], selected(ask()))
xinput.key("Right", ("Shift",))
time.sleep(0.2)
told = ask()
check("Shift+Right begins at its first letter", selected(told) == [(label(told, "Before the")["text"], 0, 1)], selected(told))
picture("first-letter")
xinput.key("Right", ("Shift",))
time.sleep(0.2)
same("the next takes another", copied(), PARAGRAPH[:2])
for key in ("Down", "End"):
    xinput.key("Escape")
    told = ask()
    check("Escape lets go of it and leaves the keyboard there", selected(told) == [] and has_the_keys(told, "Before the"), (selected(told), told["keys"]))
    xinput.key(key, ("Shift",))
    time.sleep(0.2)
    same(f"Shift+{key} takes all of a paragraph of one line, and nothing after it", copied(), PARAGRAPH)
picture("paragraph")
check("and none of it answered or asked anything", ask()["answers"] == 0 and "div:dialog" not in ask()["ids"])
xinput.key("Escape")

# ---- One height in a call's line (DQ-466) ----

told = bring("seq 60")
row = label(told, "seq 60")
parts = [t for t in told["texts"] if abs(t["box"][1] + t["box"][3] / 2 - row["box"][1] - row["box"][3] / 2) < 4]
name, status = min(parts, key=lambda t: t["box"][0]), max(parts, key=lambda t: t["box"][0])
check("the line has its name, what it was for and its outcome", len(parts) >= 3, [t["text"] for t in parts])


def ground(told, one):
    """From where to where the column between two letters of a label changes its colour as it is selected: the ground's height there."""
    x = int(one["box"][0] + one["places"][1][0])
    middle_ = int(one["box"][1] + one["box"][3] / 2)
    width, height, lines = xinput.pixels()
    del width
    return x, [bytes(lines[y][x * 3:x * 3 + 3]) for y in range(max(0, middle_ - 20), min(height, middle_ + 20))], max(0, middle_ - 20)


xinput.move(5, 5)
told = still()
plain = [ground(told, one) for one in parts]
drag((name["box"][0] + 1, name["box"][1] + name["box"][3] / 2), (status["box"][0] + status["places"][len(status["text"])][0] + 3, status["box"][1] + status["box"][3] / 2))
xinput.move(5, 5)
told = still()
check("all of the line is selected", all(any(t["text"] == one["text"] and t["length"] > 0 for t in told["texts"]) for one in parts), selected(told))
spans = {}
for one, (x, was, top) in zip(parts, plain):
    now = ground(told, one)[1]
    changed = [top + index for index, (a, b) in enumerate(zip(was, now)) if a != b]
    spans[one["text"]] = (changed[0], changed[-1] + 1) if changed else None
check("what is selected of it has one height, the line's 20", None not in spans.values() and len(set(spans.values())) == 1 and all(end - begin == 20 for begin, end in spans.values()), spans)
picture("line")

drive.finish()
