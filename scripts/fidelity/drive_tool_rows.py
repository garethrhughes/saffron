#!/usr/bin/env python3
"""Takes a picture of each step of the tool-rows fixture and looks at the pixels of its boxes. Run by check-tool-rows.sh, never directly.

In each picture, for every box that is wholly in view:
  - its rows meet: none begins after the end of the one before, and there are as many boxes, with as many rows, as the step says;
  - columns in its padding, at both sides, have one colour from its top line to its bottom line;
  - a column down its middle has that colour too, but on the lines that hold text;
  - its sides have one colour from corner to corner. Where the scale is no whole number, a side covers a part of its second pixel, and where two rows lie over
    each other that part is covered twice: how far it is off is measured and said, not judged. At 100% it must be nothing;
  - a status is on the baseline of its command (at the scales that are no whole number, within a pixel);
  - nothing but text lines is in it: the pixels round each place where two rows meet are the fill from side to side.
"""
import json
import os
import sys
import time

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "window-frame"))
import frame_tools  # noqa: E402
import numpy as np  # noqa: E402
from PIL import Image  # noqa: E402

OUT, SIZE, SCALE, APP = sys.argv[1], sys.argv[2], float(sys.argv[3]), int(sys.argv[4])
INSET, RADIUS = 6, 10  # within the 14 of padding; the corner
ROUNDING = 1  # of 255: what a graphics card's sums are off by
failures = 0
second_pixel = 0


def differs(pixels, colour):
    return (abs(pixels - colour) > ROUNDING).any(axis=-1)


def wait_for(path):
    end = time.time() + 60
    while not os.path.exists(path):
        if time.time() > end or not os.path.exists(f"/proc/{APP}"):
            sys.exit(f"FAILED: {os.path.basename(path)} never came")
        time.sleep(0.02)


def shot(path):
    # On a busy machine KWin gives up on a picture it has begun to send. The step stays as it is until its picture is there.
    for _ in range(9):
        try:
            return frame_tools.shot(path)
        except SystemExit as given_up:
            print(given_up, file=sys.stderr, flush=True)
    return frame_tools.shot(path)


def check(step, ok, what, detail=""):
    global failures
    if not ok:
        failures += 1
        print(f"FAIL {step}: {what} {detail}".rstrip(), flush=True)


def boxes_of(elements):
    """The rows from top to bottom, those that meet put together."""
    rows = sorted(((e["y"], e["y"] + e["h"], e["x"], e["x"] + e["w"]) for e in elements if e["id"] == "div:tool-box"), key=lambda row: row[0])
    boxes = []
    for row in rows:
        # A row may lie a pixel over the one before; it must not begin under its end.
        if boxes and row[0] <= boxes[-1][-1][1]:
            boxes[-1].append(row)
        else:
            boxes.append([row])
    return boxes


def baselines(pixels, box, fill, px):
    """Where the letters of the second row's name and of its status end: Glob and done, which have none that go lower."""
    (y0, y1, x0, x1) = box[1]
    for left, right in ((x0 + 14, x0 + 50), (x1 - 46, x1 - 14)):
        inked = np.nonzero((abs(pixels[px(y0 + 1):px(y1 - 1), px(left):px(right)] - fill).max(axis=2) > 60).any(axis=1))[0]
        yield px(y0 + 1) + int(inked.max()) if len(inked) else -1


def look(step, expected):
    global second_pixel
    elements = json.load(open(os.path.join(OUT, step + ".json")))
    pixels = np.array(Image.open(os.path.join(OUT, step + ".png")).convert("RGB")).astype(int)
    width, height = (int(part) for part in SIZE.split("x"))
    window = next(e for e in elements if e["id"] == "main")
    check(step, abs(window["x"] + window["w"] - width) <= 1, "the window fills the screen", window)
    bottom = min([e["y"] for e in elements if e["id"] == "input:#dr-msg"] + [height])
    top = max([e["y"] + e["h"] for e in elements if e["id"] == "header:thread"] + [0])
    boxes = boxes_of(elements)
    check(step, [len(box) for box in boxes] == expected, "rows in each box", f"{[len(box) for box in boxes]}, not {expected}; {boxes}")
    seen = 0
    for box in boxes:
        y0, y1, x0, x1 = box[0][0], box[-1][1], box[0][2], box[0][3]
        if y0 < top or y1 > bottom:
            continue

        seen += 1
        px = lambda value: int(round(value * SCALE))  # noqa: E731
        inner = slice(px(y0 + 2) + 1, px(y1 - 2) - 1)
        fill = pixels[px(y0 + 5), px((x0 + x1) / 2)]

        def one_colour(name, column, colour=None):
            colour = column[0] if colour is None else colour
            wrong = np.nonzero(differs(column, colour))[0]
            check(step, len(wrong) == 0, name, f"{len(wrong)} px, first at {inner.start + wrong[0] if len(wrong) else 0}: {column[wrong[0]] if len(wrong) else ''} for {colour}")

        for x in (x0 + INSET, x1 - INSET):
            one_colour(f"the padding at {x:.0f}", pixels[inner, px(x)], fill)
        # The sides, a corner away from each end.
        sides = slice(px(y0 + RADIUS) + 1, px(y1 - RADIUS) - 1)
        for x in (px(x0), px(x1) - 1):
            side = pixels[sides, x]
            if len(side) == 0:
                check(step, False, f"the side at {x}", "is shorter than its corners")
                continue

            wrong = np.nonzero(differs(side, side[0]))[0]
            check(step, len(wrong) == 0 and differs(side[0], fill), f"the side at {x}", f"{len(wrong)} px, first at {sides.start + wrong[0] if len(wrong) else 0}")
        for x in (px(x0) + 1, px(x1) - 2):
            side = pixels[sides, x]
            off = int(abs(side - np.median(side, axis=0)).max()) if len(side) else 0
            second_pixel = max(second_pixel, off)
            check(step, SCALE != 1 or off == 0, f"inside the side at {x}", f"off by {off}")
        # The lines at the top and the bottom, in the middle column.
        middle = px((x0 + x1) / 2)
        # Where the scale is no whole number, a line may lie on two pixels and cover little of the outer one.
        for name, rows in (("the top line", (px(y0), px(y0) + 1)), ("the bottom line", (px(y1) - 1, px(y1) - 2))):
            check(step, any(differs(pixels[y, middle], fill) for y in rows), name, f"{pixels[rows[0], middle]} at {rows[0]}")
        if step.endswith("-eight"):
            name, status = baselines(pixels, box, fill, px)
            check(step, name > 0 and abs(name - status) <= (0 if SCALE == 1 else 1), "the status is on the baseline of its command", f"{status}, not {name}")
        # Round each place where two rows meet, from side to side.
        for row in box[1:]:
            band = pixels[px(row[0]) - 1:px(row[0]) + 2, px(x0 + 3):px(x1 - 3)]
            wrong = np.nonzero(differs(band, fill))
            check(step, len(wrong[0]) == 0, f"where rows meet at {row[0]}", f"{len(wrong[0])} px, one {band[wrong][0] if len(wrong[0]) else ''} for {fill}")
        # The middle, but for the text: the first line's and, under a tail or an opened output, the rest of the row but its last 3.
        for index, row in enumerate(box):
            after_text = row[1] - 2 if index < len(box) - 1 else row[1] - 9
            part = pixels[px(after_text) + 1:px(row[1] - (0 if index < len(box) - 1 else 2)) - 1, middle]
            if len(part):
                check(step, not differs(part, fill).any(), f"the middle under row {index + 1}")
    check(step, seen > 0, "a box is in view")
    return seen


open(os.path.join(OUT, "begin"), "w").close()
wait_for(os.path.join(OUT, "steps.json"))
wait_for(os.path.join(OUT, "00-grow-1.shown"))
steps = json.load(open(os.path.join(OUT, "steps.json")))
for step in steps:
    path = os.path.join(OUT, step["name"])
    wait_for(path + ".shown")
    shot(path + ".png")
    open(path + ".taken", "w").close()
seen = sum(look(step["name"], step["rows"]) for step in steps)
print(f"{len(steps)} pictures, {seen} boxes looked at, " + ("ok" if failures == 0 else f"{failures} FAILED") + (f"; the second pixel of a side off by {second_pixel} of 255 at most" if second_pixel else ""))
sys.exit(1 if failures else 0)
