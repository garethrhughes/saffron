"""A vttest-like subset, the same for every view. The child is `stty raw -echo; sleep`, so nothing but the checks draws."""
import re
from term import *
import xinput
from PIL import Image


def screen(): return state()["screen"]
def reset(): feed("\x1bc\x1b[2J\x1b[H"); s = state(); return s["y"]
def at(s, r): return s["screen"][r] if r < len(s["screen"]) else ""
def size(c, r):
    ask(f"size {c} {r}"); s = until(lambda s: s["cols"] == c and s["rows"] == r, f"size {c}x{r}"); time.sleep(.2); return s
def pixel(col, row, dx=.5, dy=.5):
    s = state(); xinput.capture(OUT + "/px.png"); im = Image.open(OUT + "/px.png").convert("RGB")
    return "#%02x%02x%02x" % im.getpixel((int((col + dx) * s["cell"][0]), int((row + dy) * s["cell"][1])))


s = size(80, 24); check("80x24", (s["cols"], s["rows"]) == (80, 24), f"cell {s['cell']} widget {s['widget']}")
top = reset()
feed("\x1b[5;10HX\x1b[3AU\x1b[2BD\x1b[4DL\x1b[12;1Hrow12\x1b[20Gcol20\x1b[7dv7"); s = state()
check("cursor addressing (CUP CUU CUD CUB CHA VPA)", at(s, 4)[9] == "X" and at(s, 1)[10] == "U" and at(s, 3).rstrip() == " " * 8 + "L" + "  D" and at(s, 11).startswith("row12" + " " * 14 + "col20") and "v7" in at(s, 6), at(s, 3))
reset(); feed("A" * 80); s = state(); one = s["x"], s["y"]; feed("B"); s = state()
check("wrap waits at the last column", at(s, 0) == "A" * 80 and at(s, 1) == "B" or at(s, 0) == "A" * 80 + "B", f"{one} then {s['x']},{s['y']-top}")
reset(); feed("abcdef\x1b[1;3H\x1b[2@\r\n123456\x1b[2;2H\x1b[3P\r\nkeep\x1b[Kx\x1b[2D\x1b[1K"); s = state()
check("insert, delete, erase in line (ICH DCH EL)", at(s, 0) == "ab  cdef" and at(s, 1) == "156" and at(s, 2).strip() == "x", [at(s, i) for i in range(3)])
reset(); feed("".join(f"\x1b[{i};1Hline{i}" for i in range(1, 11)) + "\x1b[3;6r\x1b[6;1H\n\n\x1b[3;1H\x1bM\x1b[r"); s = state()
check("scroll region with index and reverse index", [at(s, i) for i in range(8)] == ["line1", "line2", "", "line5", "line6", "", "line7", "line8"], [at(s, i) for i in range(8)])
reset(); feed("1\r\n2\r\n3\r\n4\x1b[2;1H\x1b[1L\x1b[4;1H\x1b[1M"); s = state()
check("insert and delete lines (IL DL)", [at(s, i) for i in range(4)] == ["1", "", "2", "4"], [at(s, i) for i in range(4)])
reset(); feed("\x1b[5;10r\x1b[?6h\x1b[1;1HO\x1b[?6l\x1b[r"); s = state(); check("origin mode", at(s, 4) == "O")
reset(); feed("before\x1b[?1049h\x1b[2J\x1b[Halt"); a = screen()[0]; feed("\x1b[?1049l"); s = state()
check("alternate screen and back", a == "alt" and at(s, 0) == "before" and s["x"] == 6, [a, at(s, 0)])
reset(); feed("\x1b(0lqqk\x1b(B|"); check("line drawing", screen()[0] == "┌──┐|", screen()[0])
reset(); feed("a\x1b[4b\tT"); check("repeat and tab", screen()[0].startswith("aaaaa") and screen()[0].rstrip().endswith("T"), screen()[0])
reset(); feed("\x1b#8"); s = state(); check("DECALN fills the screen", all(l == "E" * 80 for l in s["screen"][:24]))

reset(); feed("\x1b[31m█\x1b[0m\x1b[38;5;196m█\x1b[38;2;1;200;99m█\x1b[0;48;2;10;20;200m \x1b[0;7m \x1b[0m\x1b[94m█"); xinput.move(1200, 800)
px = [pixel(i, 0) for i in (0, 1, 2, 3, 4, 5)]
check("palette, 256 and true colour, inverse (pixels)", px == ["#e06c75", "#ff0000", "#01c863", "#0a14c8", "#abb2bf", "#61afef"], px)
check("background and cursor colour (pixels)", pixel(40, 10) == "#21252b" and pixel(6, 0) == "#d7dce5", [pixel(40, 10), pixel(6, 0)])

for name, text, width in (("CJK wide", "漢字", 4), ("combining mark", "e\u0301x", 2), ("emoji", "👍", 2), ("emoji with ZWJ", "👩‍💻", 2), ("flag", "🇳🇿", 2), ("variation selector 16", "❤️", 2)):
    reset(); feed(text + "|"); s = state()
    check(f"width: {name} is {width}", s["x"] == width + 1, f"cursor {s['x']}, text kept: {text in at(s, 0)}")
reset(); feed("漢字漢字|\r\nabcdefgh|\x1b[2;30H"); xinput.capture(OUT + "/wide.png")
im = Image.open(OUT + "/wide.png").convert("RGB"); cw, ch = state()["cell"]
bar = lambda row: [x for x in range(int(8 * cw) + 1, int(9 * cw) + 3) if max(im.getpixel((x, int((row + .5) * ch)))) > 100]
check("a bar after 4 wide characters lines up with one after 8 narrow", bar(0) and bar(0) == bar(1), [bar(0), bar(1)])

size(80, 24); reset(); long = "".join(chr(65 + i % 26) for i in range(150)); feed(long + "\r\nnext"); size(160, 24); s = state()
wide = at(s, 0) == long and at(s, 1) == "next"
size(60, 24); time.sleep(.3); seen = "".join(screen()); joined = len(seen) > 64 and (long + "next").endswith(seen); size(80, 24)
check("resize reflows a wrapped line, wider and narrower", wide and joined, [wide, joined, f"{len(seen)} of 154 characters still on screen, the rest scrolled back"])

sent(); feed("\x1b[?2004h"); paste("one\ntwo"); a = sent(); feed("\x1b[?2004l"); paste("one\ntwo"); b = sent()
check("bracketed paste", a == b"\x1b[200~one\rtwo\x1b[201~" and b == b"one\rtwo", [a, b])
cw, ch = state()["cell"]
feed("\x1b[?1000h\x1b[?1006h"); xinput.click(10.5 * cw, 4.5 * ch); a = sent(); feed("\x1b[?1000l\x1b[?1002h"); sent(); xinput.drag(10.5 * cw, 4.5 * ch, 14.5 * cw, 4.5 * ch, 4); b = sent()
xinput.scroll(1); c = sent(); feed("\x1b[?1002l\x1b[?1006l")
check("mouse: press and release (SGR)", a == b"\x1b[<0;11;5M\x1b[<0;11;5m", a)
check("mouse: drag motion", b"\x1b[<32;" in b, b)
check("mouse: wheel", b"\x1b[<65;" in c, c)
feed("\x1b[6n"); a = sent(); feed("\x1b[c"); b = sent(); check("answers: cursor position, device attributes", re.match(rb"\x1b\[\d+;\d+R", a) and b.startswith(b"\x1b[?"), [a, b])
reset(); feed("\x1b[3J" + "".join(f"{i}\r\n" for i in range(12000))); time.sleep(.5); s = state(); check("scrollback is capped at 10,000", 10000 <= s["lines"] <= 10024, s["lines"])
reset(); feed("select this text please"); xinput.drag(7.2 * cw, .5 * ch, 15.8 * cw, .5 * ch); s = state(); xinput.capture(OUT + "/select.png")
check("a drag selects, and the selection is readable as text", s["selection"].strip() in ("this text", "this tex"), repr(s["selection"]))
done()
