"""What AT-SPI (a screen reader's view) gets from each. Run with GTK_A11Y=atspi. Also fish as the terminal's own child."""
import gi
gi.require_version("Atspi", "2.0")
from gi.repository import Atspi, GLib
from term import *
import xinput

print("fish at its prompt:", ask("prompt")); send("sleep 2\r"); time.sleep(.5); print("fish running sleep:", ask("prompt")); time.sleep(2)
send("echo a line for the reader\r"); time.sleep(.4)
Atspi.init(); events = []
listener = Atspi.EventListener.new(lambda e, *_: events.append(e.type))
for name in ("object:text-changed", "object:text-caret-moved", "object:state-changed:focused"): listener.register(name)


def walk(node, depth=0):
    yield depth, node
    for i in range(node.get_child_count()):
        child = node.get_child_at_index(i)
        if child: yield from walk(child, depth + 1)


desktop = Atspi.get_desktop(0)
for i in range(desktop.get_child_count()):
    app = desktop.get_child_at_index(i)
    if "erminal" not in (app.get_name() or "") + str(app.get_process_id()) and app.get_child_count() == 0: continue
    for depth, node in walk(app):
        text = node.get_text_iface()
        said = ""
        if text:
            n = Atspi.Text.get_character_count(text); said = f" TEXT {n} chars, caret {Atspi.Text.get_caret_offset(text)}: {Atspi.Text.get_text(text, 0, n).strip()[-60:]!r}"
        print("  " * depth + f"{node.get_role_name()} name={node.get_name()!r} focused={node.get_state_set().contains(Atspi.StateType.FOCUSED)}{said}")
events.clear(); xinput.click(30, 30); xinput.text("echo hi"); xinput.key("Return")
loop = GLib.MainLoop(); GLib.timeout_add(700, loop.quit); loop.run()
print("events while typing 8 keys:", {t: events.count(t) for t in set(events)})
