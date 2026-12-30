#!/usr/bin/env python3
"""Selects the text of every card, divider and header in the real window (feature 0048, part 3): that no button is pressed by it, that no part of it counts as read, that no
label cuts what it draws, and what is copied. Run by check-text-selection.sh, never directly.
"""
import os
import sys
import time

if os.environ.get("SAFFRON_FIDELITY_INNER") != "1":
    sys.exit("drive_card_selection: run this through scripts/fidelity/check-text-selection.sh; it sends synthetic input")

import selection_drive as drive  # noqa: E402
import xinput  # noqa: E402
from selection_drive import ask, check, clipped, copied, drag, middle, names, picture, same, still, wait_for  # noqa: E402

# Longer than a card's buttons wait (400 ms) and what stands on the screen takes to count as seen (250 ms).
WAIT = 0.9


def to_the_end():
    """The end of the thread in view, the wheel beside the rows."""
    told = ask()
    xinput.move(told["list"][0] + 8, told["list"][1] + 60)
    xinput.scroll(40)
    return still()


def read(told):
    """The texts on the screen in the order they are read: from the top, and from the left."""
    return sorted(told["texts"], key=lambda t: (t["box"][1] + t["box"][3] / 2, t["box"][0]))


def shows(told, box):
    top, bottom = told["list"][1], told["list"][1] + told["list"][3]
    return box[1] >= top + 2 and box[1] + box[3] <= bottom - 2


def uncut(told, name):
    check(f"{name}: no label cuts what it draws", not any(t["cut"] for t in told["texts"]), [t["text"][:80] for t in told["texts"] if t["cut"]])


def nobody_answered(name, told, had):
    """Nothing was answered or asked, and the keyboard is where it was: on `had`, the button of a card that has it."""
    check(name, told["answers"] == 0 and told["button"] == had and "div:dialog" not in told["ids"], (told["answers"], told["button"], had))


def leaves_the_buttons():
    xinput.click(*middle(ask()["ids"]["input:#dr-msg"]))
    time.sleep(0.5)


def a_letter(text, letter=1):
    """The point of a letter of this label."""
    x, y, high = text["places"][letter]
    return text["box"][0] + x, text["box"][1] + y + high / 2


# ---- What stands between the messages, and what an agent returned (AC-17, AC-18) ----

told = still()
xinput.click(*middle(told["ids"]["header:thread"]))
ask("lines")
told = to_the_end()
uncut(told, "the lines")
check("they are drawn", any(t["text"] == "RETURNED" for t in told["texts"]), [t["text"][:30] for t in told["texts"]])
picture("lines")
first = next(t for t in told["texts"] if t["text"].startswith("Pushed"))
last = next(t for t in told["texts"] if t["text"] == "3.5")
texts = read(told)
between = texts[texts.index(first):texts.index(last) + 1]
drag(a_letter(first, 0), a_letter(last, 3))
got = copied()
check("a drag over them copies each in the order they are read", got is not None and got.startswith("Pushed ") and got.endswith("score  Set by the reviewer.\n  3.5"), got)
check("and every text that is drawn", got is not None and all(t["text"] in got for t in between), [t["text"] for t in between if t["text"] not in (got or "")])
picture("lines-selected")
xinput.key("Escape")
time.sleep(0.6)
xinput.click(*a_letter(first), 3)
time.sleep(0.4)
check("a right press on one with nothing selected opens nothing", not ask()["menu"])

# ---- Each card (AC-11 to AC-14) ----

COPIES = {
    "command": "The agent wants to run a command\n\nnpm install --save-dev msw\nnpm test\n\n",
    "network": "The agent wants to run a command\n\nnpm install --save-dev msw\nnpm test\n\nIn src/app/\n\nThis line is not in the last commit's commands.yml.\n\nThis command asks for the network.\n\nThe agent says: ",
    "connection": "developer wants to use notes\n\nTool  append\n\nInput\n{\n  \"note\": \"Shopping\"\n}\n\n",
}
for card in ("command", "network", "connection", "changed", "commands", "gate", "rounds"):
    ask("card:" + card)
    told = to_the_end()
    time.sleep(WAIT)
    told = ask()
    uncut(told, card)
    picture("card-" + card)
    texts = [t for t in read(told) if shows(told, t["box"])]
    # The card is the last row: its buttons are under the returned block's own. A drag begins on the last text over them.
    over = max([b["box"][1] for b in told["buttons"] if b["name"] == "Returned JSON"], default=0)
    buttons = [b for b in told["buttons"] if shows(told, b["box"]) and (b["id"] or "").startswith("button:") and b["box"][1] > over]
    check(f"{card}: it has buttons in view", len(buttons) >= 2, [b["name"] for b in told["buttons"]])
    text = next(t for t in reversed(texts) if len(t["text"]) > 12 and t["box"][1] + t["box"][3] <= min(b["box"][1] for b in buttons) + 1)
    for button in buttons:
        leaves_the_buttons()
        drag(a_letter(text, 2), middle(button["box"]))
        now = ask()
        nobody_answered(f"{card}: a drag that ends on {button['name']} presses nothing", now, None)
        check(f"{card}: and selected text", any(t["length"] > 0 for t in now["texts"]), button["name"])
        xinput.key("Escape")
        time.sleep(0.5)
        drag(middle(button["box"]), a_letter(text, 2))
        now = ask()
        nobody_answered(f"{card}: one that begins on {button['name']} neither", now, button["name"] if now["button"] else None)
        check(f"{card}: and selects nothing", all(t["length"] == 0 for t in now["texts"]), button["name"])
    leaves_the_buttons()
    told = ask()
    if card in COPIES:
        begin = next(t for t in told["texts"] if t["text"] == COPIES[card].split("\n")[0])
        end = read(told)[-1]
        drag(a_letter(begin, 0), a_letter(end, 3))
        got = copied()
        check(f"{card}: it is copied as it is drawn", got is not None and got.startswith(COPIES[card]), got)
        if card == "network":
            check("network: with its code, and the notice says so", "\\u{202E}list" in got and "codes" in ask()["heard"][-1], ask()["heard"][-1:])
        picture(f"card-{card}-selected")
        xinput.click(*a_letter(begin, 3), 3)
        told = wait_for(lambda t: t["menu"], 5)
        check(f"{card}: the menu on it is the selection's", names(told) == ["Copy", "Copy as Markdown", "Select all"], names(told))
        xinput.key("Escape")
        time.sleep(0.4)
        xinput.key("Escape")
        time.sleep(0.4)
        nobody_answered(f"{card}: two times Escape closed it and let go", ask(), None)

# ---- A command longer than anyone reads (AC-12, AC-15) ----

LINES = [f"echo line {line}" for line in range(1, 5001)]
ask("card:long")
told = still()
title = next((t for t in told["texts"] if t["text"].startswith("The agent wants")), None)
back = False
for _ in range(300):
    if title is not None and shows(told, title["box"]):
        break
    # Far steps up through the command, short ones once the title was passed.
    back = back or told["scroll"] == 0 or (title is not None and title["box"][1] > told["list"][1])
    xinput.move(told["list"][0] + 8, told["list"][1] + 60)
    xinput.scroll(3 if back else 60, down=back and (title is None or title["box"][1] > told["list"][1]))
    told = still()
    title = next((t for t in told["texts"] if t["text"].startswith("The agent wants")), None)
check("a command of 5,000 lines is shown from its beginning", title is not None and shows(told, title["box"]), told["scroll"])
leaves_the_buttons()
ask()
drive.away = 0
x, y, w, h = told["list"]
drag(a_letter(title, 0), (title["box"][0] + 200, y + h - 40), (x + w / 2, y + h + 60), held=lambda: time.sleep(3))
ask()
print(f"     a drag over a command of 5,000 lines: the UI thread away {drive.away} ms at most", flush=True)
picture("card-long")
nobody_answered("long: nothing is answered", ask(), None)
drive.away = 0
xinput.key("a", ("Control",))
wait_for(lambda t: any("selected" in said for said in t["heard"][-1:]), 60)
got = copied()
check("long: all of it is copied", got is not None and "\n".join(LINES) in got, len(got or ""))
print(f"     Ctrl+A and Ctrl+C with it: the UI thread away {drive.away} ms at most", flush=True)
xinput.key("Escape")
allow = None
turns = 0
for turns in range(1, 81):
    before = told["scroll"]
    told = to_the_end()
    allow = next((b for b in told["buttons"] if (b["name"] or "").startswith("Allow once")), None)
    if (allow is not None and shows(told, allow["box"])) or told["scroll"] == before:
        break
time.sleep(WAIT)
told = ask()
# Where the wheel came to, and where the list ends: a list that is at its end with the button out of view has rows that are measured lower than they are drawn.
numbers = {"scroll": told["scroll"], "end": told["extent"] - told["list"][3], "extent": told["extent"], "list": told["list"], "button": allow and allow["box"], "turns of 40 clicks": turns}
print(f"     long: at its end {numbers}", flush=True)
check("long: Allow once is in view at its end", allow is not None and shows(told, allow["box"]), numbers)
if allow is not None:
    xinput.click(*middle(allow["box"]))
    time.sleep(0.6)
    told = still()
    # The read check went with feature 0049 (R-102): the press answers, and once.
    check("long: and a press on it answers, once", told["answers"] == 1, told["answers"])
    picture("card-long-answered")

drive.finish()
