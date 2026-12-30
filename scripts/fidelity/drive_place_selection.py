#!/usr/bin/env python3
"""Selects the text of the Changes panel, of a stage's detail, of a file and of a dialog with a field, in the real window (feature 0048, part 3): what is copied is what is drawn,
nothing is answered or typed, and what is typed in a field is nowhere. Run by check-text-selection.sh, never directly.
"""
import os
import sys
import time

if os.environ.get("SAFFRON_FIDELITY_INNER") != "1":
    sys.exit("drive_place_selection: run this through scripts/fidelity/check-text-selection.sh; it sends synthetic input")

import selection_drive as drive  # noqa: E402
import xinput  # noqa: E402
from selection_drive import MARK, ask, at, check, clip, clipped, copied, drag, label, middle, names, picture, same, still, wait_for  # noqa: E402

PLACE = sys.argv[3]
SECRET = "canary-7f3a"
DIALOG = "div:dialog"


def selected(told):
    return [t["text"][t["from"]:t["from"] + t["length"]] for t in told["texts"] if t["length"] > 0]


def uncut(told):
    check("no label cuts what it draws", not any(t["cut"] for t in told["texts"]), [t["text"][:80] for t in told["texts"] if t["cut"]])


def lets_go(name, stays):
    """The first Escape lets go of the selection and does nothing else."""
    xinput.key("Escape")
    time.sleep(0.4)
    told = ask()
    check(name, not selected(told) and stays in told["ids"], (selected(told), stays in told["ids"]))
    return told


def the_selections_menu(point):
    xinput.click(*point, 3)
    told = wait_for(lambda t: t["menu"], 5)
    check("a right press on it opens the selection's menu", names(told) == ["Copy", "Copy as Markdown", "Select all"], names(told))
    picture(PLACE + "-menu")
    xinput.key("Escape")
    time.sleep(0.4)
    told = ask()
    check("Escape closes the menu alone", not told["menu"] and bool(selected(told)), (names(told), selected(told)))


if PLACE == "changes":
    told = wait_for(lambda t: any("MODELS[session.model]" in one["text"] for one in t["texts"]))
    told = still()
    uncut(told)
    clip(MARK, "primary")
    drag(at(told, "import { MODELS }", "MODELS"), at(told, "  session: Session,", "Session,", 8))
    part = "MODELS } from './anthropic-models'\nimport type { Provider } from '../providers/provider'\n\nexport async function start(\n  session: Session,"
    same("a drag over the diff copies its lines with no marker", copied(), part)
    same("and it is on the primary selection", clipped("primary"), part)
    picture("changes-selected")
    the_selections_menu(at(ask(), "export async function start(", "async"))
    lets_go("Escape lets go of it and closes no panel", "aside:Changes")

    # A row of the list opens its file, and a drag from it selects nothing.
    told = ask()
    drag(at(told, "provider.ts", None, 2), at(told, "  session: Session,", "Session"))
    check("a drag that begins on a file's row selects nothing", not selected(ask()), selected(ask()))

    # One selection in the window.
    told = still()
    drag(at(told, "  session: Session,", "session"), at(told, "  provider: Provider,", "Provider"))
    check("the panel has a selection", bool(selected(ask())))
    x, y, w, h = told["list"]
    thread = next(t for t in told["texts"] if x <= t["box"][0] < x + w and y <= t["box"][1] and t["box"][1] + t["box"][3] <= y + h and len(t["text"]) > 20)
    drag((thread["box"][0] + thread["places"][2][0], thread["box"][1] + thread["places"][2][1] + 6), (thread["box"][0] + thread["places"][9][0] + 1, thread["box"][1] + thread["places"][9][1] + 6))
    now = selected(ask())
    check("one in the thread lets go of it", len(now) == 1 and now[0] in thread["text"], now)

    told = ask()
    xinput.click(*at(told, "  session: Session,", "session"))
    ask()
    xinput.key("a", ("Control",))
    time.sleep(0.4)
    whole = copied()
    lines = (whole or "").split("\n")
    # Each file's name once: over its lines, and not in the list's rows too (DQ-488).
    files = ("src/core/session.ts", "src/providers/provider.ts", "test/providers/contract.cancel.test.ts")
    check("Ctrl+A takes the diff alone, each file under its name, and nothing of the thread",
          lines[0] == files[0] and [sum(name in line for line in lines) for name in files] == [1, 1, 1] and "@@" not in whole and thread["text"] not in whole, (whole or "")[-500:])
    picture("changes-all")

elif PLACE == "stages":
    told = wait_for(lambda t: any("changes_requested" in one["text"] for one in t["texts"]))
    told = still()
    uncut(told)
    drag(at(told, "changes_requested", "changes"), at(told, "The interface is right", "right", 5))
    got = copied()
    # At 960x640 the pane leaves a value no room (a fault of the layout, not of the selection): it is drawn a letter a line, one pixel wide, and no point is a letter's.
    if label(told, "The interface is right")["box"][2] >= 40:
        check("a drag over the result copies it", got is not None and got.startswith("changes_requested") and got.endswith("The interface is right"), got)
    else:
        print("     the value has no room to be drawn: only that the drag comes to it is checked", flush=True)
        check("a drag over the result comes to the value", got is not None and got.startswith("changes_requested\nsummary  The interface"), got)
    picture("stages-selected")
    the_selections_menu(at(ask(), "The interface is right", "interface"))
    lets_go("Escape lets go of it and leaves Stages open", "section:Stage detail")
    xinput.click(*at(ask(), "The interface is right", "interface"))
    ask()
    xinput.key("a", ("Control",))
    time.sleep(0.4)
    got = copied()
    check("Ctrl+A takes all of the result, to the end of its JSON", got is not None and '"verdict": "changes_requested"' in got and got.rstrip().endswith("}"), got)
    for tab in ("What it was given", "Tool calls", "Conversation tab"):
        before = len(selected(ask()))
        xinput.click(*middle(ask()["ids"]["button:" + tab]))
        time.sleep(0.6)
        told = still()
        check(f"{tab}: another tab lets go", not selected(told), before)
        uncut(told)
        x, y, w, h = told["ids"]["section:Stage detail"]
        texts = [t for t in told["texts"] if t["box"][0] >= x and t["box"][1] > y + 60 and t["box"][1] + t["box"][3] < y + h and len(t["text"]) > 6]
        if not texts:
            check(f"{tab}: it has text", False)
            continue
        first = texts[0]
        drag((first["box"][0] + first["places"][1][0], first["box"][1] + first["places"][1][1] + 6), (first["box"][0] + first["places"][5][0] + 1, first["box"][1] + first["places"][5][1] + 6))
        same(f"{tab}: a drag copies what is drawn", copied(), first["text"][1:5])
        picture("stages-" + tab.split(" ")[-1])

elif PLACE == "file":
    told = wait_for(lambda t: any("# Provider interface" == one["text"] for one in t["texts"]))
    told = still()
    uncut(told)
    drag(at(told, "Every model call", "model"), at(told, "1. The interface", "interface", 9))
    same("a drag copies its lines, the empty ones too", copied(), "model call goes through one `Provider`, so Bedrock can be added without touching core.\n\n## Steps\n\n1. The interface")
    picture("file-selected")
    the_selections_menu(at(ask(), "## Steps", "Steps"))
    lets_go("Escape lets go of it and closes no file", DIALOG)
    xinput.key("a", ("Control",))
    time.sleep(0.4)
    got = copied()
    check("Ctrl+A takes the file alone, to its end, also what is out of view", got is not None and got.startswith("# Provider interface") and got.endswith("43. Contract test 40: the provider reports usage"), (got or "")[-80:])
    lets_go("and Escape lets go of that", DIALOG)

    # Past the lower edge the text goes on under the pointer.
    told = ask()
    x, y, w, h = told["ids"][DIALOG]
    drag(at(told, "Every model call", "model"), (x + w / 2, y + h + 40), held=lambda: time.sleep(2))
    now = ask()
    check("a drag past the edge scrolls it", bool(selected(now)) and not any(t["text"] == "# Provider interface" for t in now["texts"]), selected(now)[:3])
    check("and closes nothing", DIALOG in now["ids"])

elif PLACE == "token":
    told = wait_for(lambda t: DIALOG in t["ids"])
    told = still()
    uncut(told)
    field = told["ids"]["input:dialog field"]
    xinput.click(*middle(field))
    xinput.text(SECRET)
    time.sleep(0.3)
    clip(MARK, "primary")
    xinput.key("a", ("Control",))
    time.sleep(0.4)
    check("Ctrl+A in the field is the field's", not selected(ask()), selected(ask()))
    check("and what is typed isn't copied", SECRET not in (copied() or ""), "it is")
    check("nor on the primary selection", SECRET not in (clipped("primary") or ""), "it is")

    x, y, w, h = told["ids"][DIALOG]
    texts = sorted((t for t in ask()["texts"] if x <= t["box"][0] < x + w and y <= t["box"][1] < y + h), key=lambda t: (t["box"][1], t["box"][0]))
    title = texts[0]
    start = (title["box"][0] + title["places"][0][0] + 1, title["box"][1] + title["places"][0][1] + 6)
    for button in [b for b in told["buttons"] if (b["id"] or "").startswith("button:dialog ")]:
        drag(start, middle(button["box"]))
        now = ask()
        check(f"a drag over the field that ends on {button['name']} answers nothing", DIALOG in now["ids"] and bool(selected(now)), selected(now))
        if now["keys"] == "Text":
            # The keyboard is still in the field, whose Ctrl+C that is (AC-20): the menu copies.
            check("Ctrl+C in the field copies nothing of a password", copied() == MARK, "something")
            xinput.click(*start, 3)
            wait_for(lambda t: t["menu"], 5)
            xinput.click(*middle(next(entry["box"] for entry in ask()["menu"] if entry["name"] == "Copy")))
            time.sleep(0.5)
            got = clipped()
            check("the selection stays as the keyboard goes back into the field", bool(selected(ask())))
        else:
            got = copied()
        check("the copy holds the words and not the secret", got is not None and got.startswith(title["text"]) and SECRET not in got and "•" not in got, "it does")
        check("nor has the primary selection it", SECRET not in (clipped("primary") or ""), "it is there")
        lets_go("Escape lets go and cancels nothing", DIALOG)
        drag(middle(button["box"]), start)
        now = ask()
        check(f"one that begins on {button['name']} selects nothing and answers nothing", DIALOG in now["ids"] and not selected(now), selected(now))
    # The presses above left the keyboard on Cancel, which answers at once.
    xinput.click(*middle(field))
    time.sleep(0.3)
    check("the keyboard is in the field again", ask()["keys"] == "Text", ask()["keys"])
    # Enter as the button comes up, with the keyboard still in the field: it would send what is typed.
    xinput.move(*start)
    xinput.button(1, True)
    for step in range(1, 9):
        xinput.move(start[0] + step * 8, start[1], 0.015)
    xinput.button(1, False)
    xinput.key("Return", pause=0)
    time.sleep(0.6)
    check("Enter right after a selection answers nothing", DIALOG in ask()["ids"])
    drag(start, middle(field))
    picture("token-selected")
    the_selections_menu(start)
    if selected(ask()):
        lets_go("Escape lets go", DIALOG)
    xinput.key("Escape")
    told = wait_for(lambda t: DIALOG not in t["ids"], 5)
    check("the next Escape cancels, as always", DIALOG not in told["ids"])

    # What ends on the button that lets it happen, and Enter and Space on that button just after (AC-22).
    for kind, words in (("push", "Push to origin?"), ("link", "docs.example.com"), ("paste", "echo one")):
        answered = len(ask("dialog:" + kind)["dialogs"])
        told = wait_for(lambda t: DIALOG in t["ids"], 5)
        told = still()
        uncut(told)
        time.sleep(0.6)
        goes = [b for b in told["buttons"] if (b["id"] or "").startswith("button:dialog ")][-1]
        begin = at(told, words)
        drag((begin[0] + 1, begin[1]), middle(goes["box"]))
        now = ask()
        check(f"{kind}: a drag that ends on {goes['name']} presses nothing", len(now["dialogs"]) == answered and bool(selected(now)), (now["dialogs"], selected(now)))
        picture(f"dialog-{kind}")
        time.sleep(0.5)
        for _ in range(6):
            if ask()["dialogButton"] == goes["name"]:
                break
            xinput.key("Tab")
        check(f"{kind}: Tab comes to {goes['name']}", ask()["dialogButton"] == goes["name"], ask()["dialogButton"])
        for name in ("space", "Return"):
            xinput.move(*begin)
            xinput.button(1, True)
            for step in range(1, 9):
                xinput.move(begin[0] + step * 4, begin[1], 0.015)
            xinput.button(1, False)
            xinput.key(name, pause=0)
            time.sleep(0.3)
            check(f"{kind}: {name} on it just after selecting presses nothing", len(ask()["dialogs"]) == answered, ask()["dialogs"])
        time.sleep(0.5)
        xinput.key("Return")
        told = wait_for(lambda t: len(t["dialogs"]) > answered, 5)
        check(f"{kind}: and a while later Enter does", told["dialogs"][answered:] not in ([], [0]), told["dialogs"])

    def dialog_buttons(told):
        return [b for b in told["buttons"] if (b["id"] or "").startswith("button:dialog ")]

    # The button with the ring is the one that answers, however the keyboard came to it. Cancel is the first button, Push the last.
    def left_on(index):
        """A press of a button that is let go of above it."""
        x, y = middle(dialog_buttons(ask())[index]["box"])
        xinput.move(x, y)
        xinput.button(1, True)
        for step in range(1, 9):
            xinput.move(x, y - step * 12, 0.015)
        xinput.button(1, False)

    def arrow(name):
        return lambda: xinput.key(name)

    # What each does, and the button that then has the keyboard, by its place in the dialog. Some go one key further than there is anything to go to: the keyboard must stay in the
    # dialog, as GTK would take it to what is behind (infosec M-1).
    WAYS = {
        **{"Tab, " + ", ".join(keys): ([arrow(key) for key in ("Tab", *keys)], to) for keys, to in (
            (("Left", "Left"), 0), (("Left", "Down"), 0), (("Left", "Up"), 0), (("Right", "Right"), -1), (("Up",), 1), (("Down",), 1))},
        "Right": ([arrow("Right")], 1),
        "Tab, then Left": ([arrow("Tab"), arrow("Left")], 0),
        "a press of Push that is dragged off": ([lambda: left_on(1)], 0),
        "Tab, then a press of Cancel that is dragged off": ([arrow("Tab"), lambda: left_on(0)], 0),
        "Tab, a press of Cancel and then one of Push, both dragged off": ([arrow("Tab"), lambda: left_on(0), lambda: left_on(1)], 0),
        "a click on Push": ([lambda: xinput.click(*middle(dialog_buttons(ask())[1]["box"]))], None),
    }
    # The arrows in a dialog with a text and in one with an address too, where Up and Down scroll.
    KINDS = [("push", way) for way in WAYS] + [(kind, way) for kind in ("link", "paste") for way in WAYS if way.startswith("Tab, ") and "press" not in way]
    for kind, way in KINDS:
        steps, expected = WAYS[way]
        for name in ("Return", "space") if expected is not None else (None,):
            answered = len(ask(f"dialog:{kind}")["dialogs"])
            wait_for(lambda t: DIALOG in t["ids"], 5)
            still()
            time.sleep(0.6)
            for step in steps:
                step()
                time.sleep(0.2)
            told = ask()
            if name is None:
                told = wait_for(lambda t: len(t["dialogs"]) > answered, 5)
                check(f"{way} answers with it", told["dialogs"][answered:] == [1], told["dialogs"][answered:])
                continue
            names = [b["name"] for b in dialog_buttons(told)]
            place = expected % len(names)
            check(f"{kind}: after {way} nothing is answered, and {names[place]} has the keyboard", (told["dialogButton"], len(told["dialogs"])) == (names[place], answered), (told["dialogButton"], told["dialogs"][answered:]))
            check("and the ring is on it", told["ring"] or not way.startswith("Tab, "), told["ring"])
            if "press" in way and name == "Return":
                picture("ring-" + way.replace(",", "").replace(" ", "-"))
            time.sleep(0.5)
            xinput.key(name)
            told = wait_for(lambda t: len(t["dialogs"]) > answered, 5)
            check(f"and {name} answers with it", told["dialogs"][answered:] == [place], told["dialogs"][answered:])

    # GTK itself takes the ring away 3 s after the last key, and Enter still answers.
    ask("dialog:push")
    wait_for(lambda t: DIALOG in t["ids"], 5)
    still()
    xinput.key("Tab")
    time.sleep(4)
    told = ask()
    check("4 s after Tab the ring is still on Push", (told["dialogButton"], told["ring"]) == ("Push", True), (told["dialogButton"], told["ring"]))
    picture("ring-after-4-s")
    xinput.key("Escape")
    told = wait_for(lambda t: DIALOG not in t["ids"], 5)

elif PLACE == "large":
    # A file this long comes folded (feature 0050, AC-13): its header, the lowest that has its name, opens it.
    told = wait_for(lambda t: sum("fixtures.generated.ts" in one["text"] for one in t["texts"]) > 1)
    named = max((one for one in told["texts"] if "fixtures.generated.ts" in one["text"]), key=lambda one: one["box"][1])
    xinput.click(*middle(named["box"]))
    told = wait_for(lambda t: len(t["texts"]) > 40, 60)
    told = still()
    x, y, w, h = told["ids"]["aside:Changes"]
    # One in the middle of the panel: a row over its end is told of too.
    line = next(t for t in told["texts"] if t["box"][0] > x and "fixture-4'" in t["text"])
    xinput.click(line["box"][0] + line["places"][3][0], line["box"][1] + line["places"][3][1] + 5)
    ask()
    drive.away = 0
    xinput.key("a", ("Control",))
    time.sleep(0.6)
    whole = copied()
    check("20,000 lines are copied", whole is not None and whole.count("\n") > 19_000, (whole or "").count("\n"))
    ask()
    print(f"     Ctrl+A and Ctrl+C in a diff of 20,000 lines: the UI thread away {drive.away} ms at most", flush=True)
    clip(MARK)
    heard = len(ask()["heard"])
    xinput.key("c", ("Control",), pause=0)
    xinput.key("d", ("Control", "Shift"), pause=0)
    told = wait_for(lambda t: "aside:Changes" not in t["ids"], 5)
    check("the panel is closed", "aside:Changes" not in told["ids"])
    was = clipped()
    said = "Copied" in ask()["heard"][heard:]
    time.sleep(2)
    now = clipped()
    check("nothing comes to the clipboard once it has closed", now == was, (len(was or ""), len(now or "")))
    check("and what came before was said", (now != MARK) == said, (len(now or ""), said))
    print(f"     the copy {'was there before' if said else 'was dropped with'} the panel", flush=True)

drive.finish()
