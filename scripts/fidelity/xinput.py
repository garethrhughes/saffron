"""Synthetic pointer and key input for an isolated Xvfb display only, through libXtst (ctypes; no extra packages).

Never import this on a real desktop session: scripts/fidelity/run-headless.sh is the only caller's parent."""
import ctypes
import os
import subprocess
import sys
import time

if os.environ.get("SAFFRON_FIDELITY_INNER") != "1":
    sys.exit("xinput: synthetic input is for the isolated session that scripts/fidelity/run-headless.sh starts")

_x = ctypes.CDLL("libX11.so.6")
_t = ctypes.CDLL("libXtst.so.6")
_x.XOpenDisplay.restype = ctypes.c_void_p
_x.XKeysymToKeycode.argtypes = [ctypes.c_void_p, ctypes.c_ulong]
_x.XKeysymToKeycode.restype = ctypes.c_ubyte
_x.XFlush.argtypes = [ctypes.c_void_p]
_x.XSync.argtypes = [ctypes.c_void_p, ctypes.c_int]
_t.XTestFakeMotionEvent.argtypes = [ctypes.c_void_p, ctypes.c_int, ctypes.c_int, ctypes.c_int, ctypes.c_ulong]
_t.XTestFakeButtonEvent.argtypes = [ctypes.c_void_p, ctypes.c_uint, ctypes.c_int, ctypes.c_ulong]
_t.XTestFakeKeyEvent.argtypes = [ctypes.c_void_p, ctypes.c_uint, ctypes.c_int, ctypes.c_ulong]

_x.XDefaultRootWindow.argtypes = [ctypes.c_void_p]
_x.XDefaultRootWindow.restype = ctypes.c_ulong
_x.XDisplayWidth.argtypes = _x.XDisplayHeight.argtypes = [ctypes.c_void_p, ctypes.c_int]
_x.XClearArea.argtypes = [ctypes.c_void_p, ctypes.c_ulong, ctypes.c_int, ctypes.c_int, ctypes.c_uint, ctypes.c_uint, ctypes.c_int]
_x.XQueryTree.argtypes = [ctypes.c_void_p, ctypes.c_ulong, ctypes.c_void_p, ctypes.c_void_p, ctypes.c_void_p, ctypes.c_void_p]
_x.XCreateSimpleWindow.argtypes = [ctypes.c_void_p, ctypes.c_ulong, ctypes.c_int, ctypes.c_int, ctypes.c_uint, ctypes.c_uint, ctypes.c_uint, ctypes.c_ulong, ctypes.c_ulong]
_x.XCreateSimpleWindow.restype = ctypes.c_ulong
_x.XMapRaised.argtypes = _x.XDestroyWindow.argtypes = [ctypes.c_void_p, ctypes.c_ulong]
_x.XSetInputFocus.argtypes = [ctypes.c_void_p, ctypes.c_ulong, ctypes.c_int, ctypes.c_ulong]
_x.XFree.argtypes = [ctypes.c_void_p]
# An input-only window can't be cleared, and a window can go away while the tree is read: neither ends the drive.
_ignore = ctypes.CFUNCTYPE(ctypes.c_int, ctypes.c_void_p, ctypes.c_void_p)(lambda _display, _error: 0)
_x.XSetErrorHandler.argtypes = [ctypes.c_void_p]

_d = _x.XOpenDisplay(None)
if not _d:
    raise SystemExit("cannot open X display")

KEYSYMS = {"grave": 0x60, "Menu": 0xFF67, "F10": 0xFFC7, "Return": 0xFF0D, "Shift": 0xFFE1, "Control": 0xFFE3, "Tab": 0xFF09, "Escape": 0xFF1B, "Right": 0xFF53, "Left": 0xFF51, "Up": 0xFF52, "Down": 0xFF54, "End": 0xFF57, "BackSpace": 0xFF08, "Prior": 0xFF55, "Next": 0xFF56, "Home": 0xFF50, "Delete": 0xFFFF, "space": 0x20}


def _sync():
    _x.XSync(_d, 0)


def move(x, y, pause=0.05):
    _t.XTestFakeMotionEvent(_d, -1, int(round(x)), int(round(y)), 0)
    _sync()
    time.sleep(pause)


def button(n, down):
    _t.XTestFakeButtonEvent(_d, n, 1 if down else 0, 0)
    _sync()
    time.sleep(0.03)


def click(x, y, n=1, pause=0.15):
    move(x, y)
    button(n, True)
    button(n, False)
    time.sleep(pause)


def double_click(x, y):
    move(x, y)
    for _ in range(2):
        button(1, True)
        button(1, False)
    time.sleep(0.3)


def drag(x0, y0, x1, y1, steps=12):
    move(x0, y0)
    button(1, True)
    for i in range(1, steps + 1):
        move(x0 + (x1 - x0) * i / steps, y0 + (y1 - y0) * i / steps, 0.02)
    button(1, False)
    time.sleep(0.2)


def scroll(clicks, down=True):
    for _ in range(clicks):
        button(5 if down else 4, True)
        button(5 if down else 4, False)


def text(string, pause=0.05):
    for ch in string:
        key(ch, pause=pause)


def hold(name, down):
    """Presses a key, or lets it go: a modifier for a wheel or a drag made with it, or a key that is to repeat."""
    _t.XTestFakeKeyEvent(_d, _x.XKeysymToKeycode(_d, KEYSYMS[name]), 1 if down else 0, 0)
    _sync()
    time.sleep(0.05)


def key(name, modifiers=(), pause=0.12):
    sym = KEYSYMS.get(name, ord(name) if len(name) == 1 else None)
    code = _x.XKeysymToKeycode(_d, sym)
    mods = [_x.XKeysymToKeycode(_d, KEYSYMS[m]) for m in modifiers]
    for m in mods:
        _t.XTestFakeKeyEvent(_d, m, 1, 0)
    _t.XTestFakeKeyEvent(_d, code, 1, 0)
    _t.XTestFakeKeyEvent(_d, code, 0, 0)
    for m in reversed(mods):
        _t.XTestFakeKeyEvent(_d, m, 0, 0)
    _sync()
    time.sleep(pause)


def another_window():
    """Another program's window comes to the front and has the keyboard. Unlike after unfocus, the window manager doesn't give it back."""
    window = _x.XCreateSimpleWindow(_d, _x.XDefaultRootWindow(_d), 0, 0, 200, 120, 0, 0, 0xFFFFFF)
    _x.XMapRaised(_d, window)
    _sync()
    return window


def close_window(window):
    """It goes, and the window manager brings the one behind it to the front."""
    _x.XDestroyWindow(_d, window)
    _sync()


def unfocus():
    """Takes the keyboard from whichever window has it, as when the desktop gives it to another program."""
    _x.XSetInputFocus(_d, _x.XDefaultRootWindow(_d), 0, 0)
    _sync()


def expose():
    """Tells every window that its contents are lost, so each draws all of itself again and not only what it thinks has changed."""
    def tell(window):
        _x.XClearArea(_d, window, 0, 0, 0, 0, 1)
        root, parent, children, count = ctypes.c_ulong(), ctypes.c_ulong(), ctypes.POINTER(ctypes.c_ulong)(), ctypes.c_uint()
        if _x.XQueryTree(_d, window, ctypes.byref(root), ctypes.byref(parent), ctypes.byref(children), ctypes.byref(count)):
            for index in range(count.value):
                tell(children[index])
            if count.value:
                _x.XFree(children)

    _x.XSetErrorHandler(_ignore)
    tell(_x.XDefaultRootWindow(_d))
    _sync()
    time.sleep(0.6)


def height():
    return _x.XDisplayHeight(_d, 0)


def pixels():
    """The screen as (width, height, rows), each row its RGB bytes."""
    grab = subprocess.run("xwd -root -silent | ffmpeg -loglevel error -f xwd_pipe -i - -f rawvideo -pix_fmt rgb24 -", shell=True, check=True, capture_output=True).stdout
    width, height = _x.XDisplayWidth(_d, 0), _x.XDisplayHeight(_d, 0)
    return width, height, [grab[row * width * 3:(row + 1) * width * 3] for row in range(height)]


def capture(path):
    xwd = path + ".xwd"
    subprocess.run(["xwd", "-root", "-silent", "-out", xwd], check=True)
    subprocess.run(["ffmpeg", "-loglevel", "error", "-y", "-i", xwd, path], check=True)
    subprocess.run(["rm", xwd], check=True)
