"""What the drives over a selection of text have in common (feature 0048): the questions to the app (Gtk4Shell.TextSelection.cs), the hand on the pointer, and the clipboard of
their own nested session. Imported by drive_text_selection.py and drive_card_selection.py, which check-text-selection.sh runs.
"""
import json
import os
import subprocess
import sys
import time

if os.environ.get("SAFFRON_FIDELITY_INNER") != "1":
    sys.exit("selection_drive: run this through scripts/fidelity/check-text-selection.sh; it sends synthetic input")

import xinput  # noqa: E402

OUT = sys.argv[1]
MARK = "what was there before"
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


def finish():
    print("FAILED" if failures else "all of it holds", flush=True)
    sys.exit(1 if failures else 0)
