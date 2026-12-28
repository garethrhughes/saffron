#!/usr/bin/env python3
"""The box of what a blocked agent said, beside Saffron's sentence and the buttons (feature 0047, DQ-479). Run by check-said-box.sh, never directly."""
import os
import sys
import time

if os.environ.get("SAFFRON_FIDELITY_INNER") != "1":
    sys.exit("drive_said_box: run this through scripts/fidelity/check-said-box.sh; it sends synthetic input")

import selection_drive as drive  # noqa: E402
import xinput  # noqa: E402
from selection_drive import check, middle, picture, still, wait_for  # noqa: E402

BUTTONS = ("One more round", "Accept as it is", "Take over in the terminal", "Stop")
THREE_LINES = 69


def looks(name, most):
    told = still()
    ids, (_, top, _, high) = told["ids"], told["list"]
    said = ids["div:question-said"]
    parts = [said, ids["span:question-title"], ids["span:question-body"], *(ids["button:" + button] for button in BUTTONS)]
    first, last = min(part[1] for part in parts), max(part[1] + part[3] for part in parts)
    print(f"     {name}: the thread's view is {high:.0f} high, the box {said[3]:.0f}, the rest of the card from its title to its buttons {last - first - said[3]:.0f}", flush=True)
    check(f"{name}: the title, the box, the sentence and every button are in view", first >= top and last <= top + high, (first, last, top, top + high))
    check(f"{name}: the box is as high as it may be", said[3] == most or (THREE_LINES <= said[3] < most and last - first + 60 >= high), (said[3], most, last - first, high))
    picture(name)
    return told


MOST = 320 if xinput.height() >= 800 else 188
told = looks("card", MOST)

# All of it is reached by scrolling, and the box keeps its place as the drawer opens under the card.
xinput.move(*middle(told["ids"]["div:question-said"]))
xinput.scroll(2)
told = still()
place = next(t for t in told["texts"] if t["text"].startswith("Test 1 of"))["box"][1] - told["ids"]["div:question-said"][1]
check("the wheel scrolls the box, not the thread", place < -20, place)
if xinput.height() >= 900:
    xinput.key("grave", ("Control",))
    wait_for(lambda t: t["list"][3] < told["list"][3] - 100, 10)
    told = looks("drawer", MOST)
    now = next(t for t in told["texts"] if t["text"].startswith("Test 1 of"))["box"][1] - told["ids"]["div:question-said"][1]
    check("the text keeps its place as the box gives way", abs(now - place) <= 1, (place, now))
xinput.move(*middle(told["ids"]["div:question-said"]))
xinput.scroll(80)
told = still()
said, text = told["ids"]["div:question-said"], next(t for t in told["texts"] if t["text"].startswith("Test 1 of"))["box"]
check("and its last line can be scrolled to", abs(text[1] + text[3] + 9 - said[1] - said[3]) <= 1.5, (text, said))
check("nothing was answered", told["answers"] == 0)
drive.finish()
