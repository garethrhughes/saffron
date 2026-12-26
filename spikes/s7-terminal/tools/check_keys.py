"""Real key events (XTest) into each view; what reached the program, and what Saffron kept."""
import subprocess
from term import *
import xinput
from xinput import _t, _d, _sync

xinput.KEYSYMS.update({"Up": 0xFF52, "Home": 0xFF50, "PageUp": 0xFF55, "Delete": 0xFFFF, "Alt": 0xFFE9, "grave": 0x60, **{f"F{i}": 0xFFBD + i for i in range(1, 13)}})
def press(k, *mods): sent(); xinput.key(k, mods); time.sleep(.05); return sent()
def tap(keycode):
    _t.XTestFakeKeyEvent(_d, keycode, 1, 0); _t.XTestFakeKeyEvent(_d, keycode, 0, 0); _sync(); time.sleep(.1)

xinput.click(20, 20); feed("\x1bc"); sent()
C = "Control"
for name, args, want in (("letter", ("a",), b"a"), ("shift", ("a", "Shift"), b"A"), ("Ctrl+C", ("c", C), b"\x03"), ("Ctrl+D", ("d", C), b"\x04"), ("Ctrl+Z", ("z", C), b"\x1a"), ("Ctrl+K", ("k", C), b"\x0b"),
                         ("Ctrl+O", ("o", C), b"\x0f"), ("Ctrl+N", ("n", C), b"\x0e"), ("Ctrl+Space", (" ", C), b"\0"), ("Ctrl+\\", ("\\", C), b"\x1c"), ("Alt+f", ("f", "Alt"), b"\x1bf"), ("Alt+.", (".", "Alt"), b"\x1b."),
                         ("Enter", ("Return",), b"\r"), ("Tab", ("Tab",), b"\t"), ("Shift+Tab", ("Tab", "Shift"), b"\x1b[Z"), ("Escape", ("Escape",), b"\x1b"), ("Backspace", ("BackSpace",), b"\x7f"),
                         ("Up", ("Up",), b"\x1b[A"), ("Left", ("Left",), b"\x1b[D"), ("Ctrl+Right", ("Right", C), b"\x1b[1;5C"), ("Home", ("Home",), b"\x1b[H"), ("End", ("End",), b"\x1b[F"),
                         ("PageUp", ("PageUp",), b"\x1b[5~"), ("Delete", ("Delete",), b"\x1b[3~"), ("F1", ("F1",), b"\x1bOP"), ("F5", ("F5",), b"\x1b[15~"), ("F12", ("F12",), b"\x1b[24~")):
    got = press(*args); check(name, got == want, got if got != want else "")
feed("\x1b[?1h"); got = press("Up"); check("Up with application cursor keys", got == b"\x1bOA", got); feed("\x1b[?1l")

ask("claimed"); leaked = b"".join(press(k, C, "Shift") for k in "dtek") + press("grave", C)
kept = ask("claimed"); check("Saffron keeps Ctrl+Shift+D/T/E/K and Ctrl+`, the program sees nothing", kept == ["Ctrl+Shift+d", "Ctrl+Shift+t", "Ctrl+Shift+e", "Ctrl+Shift+k", "Ctrl+`"] and leaked == b"", [kept, leaked])

# Keyboard layouts of the Xvfb display only. Keycodes: 48 the ' key, 26 e, 108 right Alt, 32 o, 54 c.
subprocess.run(["setxkbmap", "-layout", "us", "-variant", "intl"], check=True); time.sleep(.6); sent()
tap(48); tap(26); time.sleep(.2); got = sent(); check("dead key: acute then e gives é", got == "é".encode(), got)
subprocess.run(["setxkbmap", "-layout", "us", "-variant", "", "-option", "compose:ralt"], check=True); time.sleep(.6); sent()
tap(108); tap(32); tap(54); time.sleep(.2); got = sent(); check("an input method's commit: Compose o c gives ©", got == "©".encode(), got)
done()
