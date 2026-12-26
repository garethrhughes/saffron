#!/usr/bin/env python3
"""Where a shell's rows are drawn, against the frame's (feature 0045, AC-7: text within 2 px).

  shell_text.py <run's out-dir of the shell fixture, 1440x900> <theme>

The frame and the fixture show the same five rows. The frame's drawer is another height (DQ-397), so each row's ink is measured from the shell's own corner: where the first row and the last begin and
end, across and down. The last ends in the cursor. Exits non-zero when an edge is more than 2 px off. Needs ffmpeg; run by check-shell.sh.
"""
import json
import os
import subprocess
import sys

MOST_OFF = 2
ROWS, TALL, WIDE = 5, 112, 560
INK = 90  # summed over the three channels: a letter's faint edge is none
HERE = os.path.dirname(os.path.realpath(__file__))
REFERENCE = os.path.join(HERE, "../../docs/design/reference")


def ink(picture, left, top):
    """Each row's ink as (left, top, right, bottom) from the shell's corner, in the design's pixels."""
    found = subprocess.run(["ffprobe", "-v", "error", "-show_entries", "stream=width", "-of", "csv=p=0", picture], check=True, capture_output=True, text=True).stdout
    scale = int(found) // 1440
    crop = f"crop={WIDE * scale}:{TALL * scale}:{round(left * scale)}:{round(top * scale)}"
    raw = subprocess.run(["ffmpeg", "-loglevel", "error", "-i", picture, "-vf", crop, "-f", "rawvideo", "-pix_fmt", "rgb24", "-"], check=True, capture_output=True).stdout
    # Under the pane's accent line, which is over the frame's first pixels.
    ground = raw[3 * WIDE * scale * 6 * scale:][:3]
    rows, row = [], None
    for y in range(6 * scale, TALL * scale):
        line = raw[3 * y * WIDE * scale:3 * (y + 1) * WIDE * scale]
        inked = [at // 3 for at in range(0, len(line), 3) if sum(abs(line[at + part] - ground[part]) for part in range(3)) > INK]
        if inked:
            row = row or [inked[0], y, 0, 0]
            row = [min(row[0], inked[0]), row[1], max(row[2], inked[-1] + 1), y + 1]
        elif row:
            rows.append([edge / scale for edge in row])
            row = None
    return rows


def corner(file, name):
    with open(file, encoding="utf-8") as text:
        read = json.load(text)
    box = next(one for one in (read if isinstance(read, list) else read["elements"]) if name(one))
    return box["x"], box["y"]


out, theme = sys.argv[1:]
frame = ink(os.path.join(REFERENCE, f"WsTerminal.{theme}.png"), *corner(os.path.join(REFERENCE, "WsTerminal.geometry.json"), lambda one: one["tag"] == "pre"))
ours = ink(os.path.join(out, "screen.png"), *corner(os.path.join(out, "geometry.json"), lambda one: "pre:shell" in one.values()))
if len(frame) != ROWS or len(ours) != ROWS:
    sys.exit(f"FAIL text: {len(ours)} rows, and {len(frame)} in the frame; {ROWS} expected")
bad = False
for name, at in (("first", 0), ("last", ROWS - 1)):
    off = [round(mine - theirs, 1) for mine, theirs in zip(ours[at], frame[at])]
    if max(map(abs, off)) > MOST_OFF:
        bad = True
    print(f"{'FAIL' if max(map(abs, off)) > MOST_OFF else 'ok  '} text: the {name} row is {off} px off the frame's (left, top, right, bottom)")
sys.exit(bad)
