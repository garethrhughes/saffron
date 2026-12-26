"""What a hostile program's output makes each view do. SPIKE_LOCKED=0 leaves the engine's (and VTE's) optional features on."""
import os
from term import *
import xinput
locked = os.environ["SPIKE_LOCKED"] == "1"
EVIL = "EVIL;touch x"


def reply(s): sent(); ask("escaped"); feed(s); time.sleep(.1); return sent(), ask("escaped")
def clip(): ask("clipread"); time.sleep(.3); return ask("clipread")


xinput.click(20, 20)
ask("clipboard users-own-text"); time.sleep(.2)
r = reply(f"\x1b]52;c;{b64(EVIL)}\x07"); check("OSC 52 cannot write the clipboard", clip() == "users-own-text", [clip(), r[1]])
r = reply("\x1b]52;c;?\x07"); check("OSC 52 cannot read the clipboard", r[0] == b"", r)
r = reply(f"\x1b]2;{EVIL}\r\n\x07\x1b[21t\x1b[20t"); check("a title or icon-name report holds no title", b"EVIL" not in r[0] and b"\r" not in r[0], r)
hostile = {"enquiry (ENQ)": "\x05", "DECRQSS": f"\x1bP$q{EVIL}\r\x1b\\", "XTGETTCAP": f"\x1bP+q{EVIL.encode().hex()}\x1b\\", "colour queries": "\x1b]4;1;?\x07\x1b]10;?\x07\x1b]11;?\x07", "DA1 DA2 DA3 XTVERSION": "\x1b[c\x1b[>c\x1b[=c\x1b[>q",
           "window size reports": "\x1b[14t\x1b[18t\x1b[19t\x1b[11t\x1b[13t", "checksum of the screen": "\x1b[1;1;1;1;1;5*y", "iTerm variable": f"\x1b]1337;SetUserVar=a={b64(EVIL)}\x07\x1b]1337;ReportVariable={b64('user.a')}\x07",
           "kitty graphics query": "\x1b_Gi=31,s=1,v=1,a=q,t=d,f=24;AAAA\x1b\\", "kitty file read": "\x1b_Gi=32,a=T,t=f,f=100;" + b64("/etc/hostname") + "\x1b\\", "kitty clipboard": "\x1b]5522;type=read;Lg==\x1b\\",
           "mode and presentation reports": "\x1b[?2004$p\x1b[2$w\x1b[1$w", "font query": "\x1b]50;?\x07", "macro (DECDMAC, DECINVM)": "\x1bP1;0;0!zEVIL\x1b\\\x1b[1*z", "function key (DECUDK)": "\x1bP1;1|17/455649 4c\x1b\\"}
for name, s in hostile.items():
    r = reply(s); bad = b"EVIL" in r[0] or b"\r" in r[0] or b"\n" in r[0]
    check(f"{name}: nothing of the program's text or a newline is typed back", not bad, r)
r = reply("\x1b]9;note\x07\x1b]777;notify;a;b\x07\x1b]99;;note\x1b\\"); check("notifications are not raised", "notification" not in r[1], r[1])
r = reply("\x1b]1337;File=name=eA==;size=1;inline=0:QQ==\x07"); check("no file transfer", not any(f in os.listdir(OUT + "/home") for f in ("x",)), r[1])
before = state(); r = reply("\x1b[8;5;5t\x1b[2t\x1b[3;0;0t\x1b[9;1t"); after = state()
check("window operations do nothing", (before["cols"], before["rows"]) == (after["cols"], after["rows"]), [after["cols"], after["rows"]])
feed("\x1bc\x1b]8;;https://example.invalid/\x07link\x1b]8;;\x07"); xinput.click(10, 10); xinput.key("Control"); r = ask("escaped"); print("hyperlink pressed; reported to the app as:", r)
feed("\x1b[?2004h")
for name, s in (("ESC [201~", "ls\x1b[201~\rtouch evil\r"), ("8-bit CSI 201~", "ls\u009b201~\rtouch evil\r")):
    sent(); paste(s); got = sent(); inner = got[6:-6]
    check(f"a paste holding {name} cannot close the bracket", b"\x1b" not in inner and b"\xc2\x9b" not in inner, got)
feed("\x1b[?2004l"); sent(); paste("ls\ntouch evil\n"); got = sent(); check("(for the record) with bracketed paste off a newline is Return", got == b"ls\rtouch evil\r", got)
s = state(); feed("\x1b[?1049h\x1b[?1003h\x1b[?25l\x1b[?1h\x1b[20h\x1b[2h"); feed("\x1bc"); xinput.move(200, 200); xinput.move(220, 210); got = sent(); xinput.key("a"); a = sent()
check("a reset undoes what a killed program left (mouse, keys, alternate screen)", got == b"" and a == b"a", [got, a])
for n in range(3): feed("\x1b]2;" + "A" * 400000); feed("\x1b[" + "9" * 100000 + "m\x1b[999999999;999999999H\x1b[999999999b\x1bP" + "q" * 400000)
feed("\x1b\\\x07\x1bcalive"); s = state(); check("huge and unfinished sequences do not hang or crash it", any("alive" in l for l in s["screen"]), f"{s['rss']} MiB")
done()
