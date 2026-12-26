"""Draws the WsTerminal frame's shell text and puts it beside the reference (argv[1], 2x) scaled to 1x."""
import sys
from term import *
import xinput
from PIL import Image
A, G, N = "\x1b[34m", "\x1b[38;2;157;165;180m", "\x1b[0m"
p = f"{A}provider-interface{N} {G}feat/provider-interface{N}> "
feed("\x1bc" + p + "git status --short\r\n M src/core/session.ts\r\n M src/providers/provider.ts\r\n?? test/providers/contract.cancel.test.ts\r\n" + p)
xinput.move(1300, 850); time.sleep(.3); xinput.capture(OUT + "/look.png")
app = Image.open(OUT + "/look.png").convert("RGB").crop((0, 0, 540, 110))
ref = Image.open(sys.argv[1]).convert("RGB"); ref = ref.resize((1440, 900), Image.BOX).crop((320, 580, 860, 690))


def rows(im):
    """Ink's left and right edge and top row of each text line."""
    w, h = im.size; px = im.load(); out = []; bg = (0x21, 0x25, 0x2b); on = False
    ink = [[x for x in range(w) if max(abs(a - b) for a, b in zip(px[x, y], bg)) > 60] for y in range(h)]
    for y, xs in enumerate(ink):
        if xs and not on: out.append([y, y, min(xs), max(xs)])
        if xs: r = out[-1]; r[1] = y; r[2] = min(r[2], *xs); r[3] = max(r[3], *xs)
        on = bool(xs)
    return out


print(VIEW, "cell", state()["cell"]); print("  app  top,bottom,left,right", rows(app)); print("  frame                    ", rows(ref))
both = Image.new("RGB", (540, 224)); both.paste(ref, (0, 0)); both.paste(app, (0, 114)); both.resize((1080, 448), Image.LANCZOS).save(OUT + "/compare.png")
