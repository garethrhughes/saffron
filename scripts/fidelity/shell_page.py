"""What the drives of the drawer's shells (drive_shell_page.py, drive_shell_engine.py) share: reading the window as a screen reader does, and one press or key at a time. In the isolated session
run-headless.sh starts only. Every wait is for what is shown to say so."""
import os
import sys
import time

if os.environ.get("SAFFRON_FIDELITY_INNER") != "1":
    sys.exit("shell_page: for the isolated session that scripts/fidelity/run-headless.sh starts")

import gi  # noqa: E402

gi.require_version("Atspi", "2.0")
from gi.repository import Atspi  # noqa: E402

import xinput  # noqa: E402

MESSAGE = "Message this thread"
checks = []
_out = "."


def start(folder):
    """Where the pictures of what failed go."""
    global _out
    _out = folder


def check(name, ok, detail=""):
    checks.append(bool(ok))
    print(("ok   " if ok else "FAIL ") + name + (f": {detail}" if detail != "" and not ok else ""), flush=True)
    if not ok:
        xinput.capture(os.path.join(_out, f"fail-{len(checks)}.png"))
    return ok


def walk(node):
    try:
        yield node
        for index in range(node.get_child_count()):
            child = node.get_child_at_index(index)
            if child is not None:
                yield from walk(child)
    except Exception:  # noqa: BLE001  a node can go away while the tree is read
        return


def shown():
    """(node, name, focused) of everything that is showing."""
    desktop = Atspi.get_desktop(0)
    for index in range(desktop.get_child_count()):
        child = desktop.get_child_at_index(index)
        if child is None or "affron" not in (child.get_name() or ""):
            continue
        for node in walk(child):
            try:
                states = node.get_state_set()
                if states.contains(Atspi.StateType.SHOWING):
                    yield node, node.get_name() or "", states.contains(Atspi.StateType.FOCUSED) and node.get_role_name() not in ("frame", "window")
            except Exception:  # noqa: BLE001
                continue


def names():
    return [name for _, name, _ in shown() if name]


def has(name):
    return name in names()


def focused():
    return next((name for _, name, focus in shown() if focus), None)


def node_of(name):
    """The last with that name: the window's own Maximise comes before the drawer's."""
    last = None
    for node, found, _ in shown():
        if found == name:
            last = node
    return last


def box_of(name):
    extents = Atspi.Component.get_extents(node_of(name), Atspi.CoordType.WINDOW)
    return extents.x, extents.y, extents.width, extents.height


def wait_for(condition, seconds=15.0):
    end = time.time() + seconds
    while time.time() < end:
        if condition():
            return True
        time.sleep(0.05)
    return False


def comes(name, what):
    return check(what, wait_for(lambda: has(name)), names()[-30:])


def goes(name, what):
    return check(what, wait_for(lambda: not has(name)), name)


def settles_on(name, what):
    return check(what, wait_for(lambda: focused() == name, 6.0), focused())


def click(name, what, at=None):
    """One press on `name` once it has stood there longer than a guarded button refuses one (400 ms, which nothing shows; see drive_terminal.py)."""
    if not wait_for(lambda: has(name)):
        return check(what, False, f"{name} is not shown: {names()[-40:]}")
    time.sleep(0.6)
    x, y, width, height = box_of(name)
    xinput.click(*(at(x, y, width, height) if at else (x + width / 2, y + height / 2)))
    return check(what, True)


def message():
    node = node_of(MESSAGE)
    return Atspi.Text.get_text(node, 0, Atspi.Text.get_character_count(node)) if node else None


def type_text(text):
    for character in text:
        xinput.key(character.lower(), ("Shift",) if character.isupper() else (), pause=0.02)


def shell_view(shell):
    return next((node for node, name, _ in shown() if name.startswith(f"Shell {shell},") and node.get_role_name() == "terminal"), None)


def on_tab(shell):
    """The middle of a shell's tab: its terminal has the same name, and comes after it."""
    node = next(node for node, name, _ in shown() if name.startswith(f"Shell {shell},") and node.get_role_name() != "terminal")
    extents = Atspi.Component.get_extents(node, Atspi.CoordType.WINDOW)
    return extents.x + 20, extents.y + extents.height / 2


def tab_of(prefix):
    return next(name for name in names() if name.startswith(prefix))
