#!/usr/bin/env python3
"""Stands where the desktop's notification service does, on the private bus of one headless run (check-notifications.sh; feature 0049, AC-4).

  record_notifications.py freedesktop|gtk <out-dir>

Prints a line once it has the service's name. Then, for the one notification that the run must send, checks what is in it, which actions the app has
on the bus, that an id which is no thread's opens nothing, and that a click opens the thread. Writes what it found to recorded.log, and passed or
failed to the pipe <out-dir>/verdict. Each step follows from a call or a signal; the only clock is the one that ends a run in which nothing comes.
"""
import os
import sys

if os.environ.get("SAFFRON_FIDELITY_INNER") != "1" or "/run/user/" in os.environ.get("DBUS_SESSION_BUS_ADDRESS", "/run/user/"):
    sys.exit("record_notifications: run this through scripts/fidelity/check-notifications.sh; it takes a service's name on the bus")

from gi.repository import Gio, GLib  # noqa: E402

KIND, OUT = sys.argv[1], sys.argv[2]
PATIENCE_SECONDS = 60
TASK = os.environ["SAFFRON_FIDELITY_NOTIFY"]
SERVICES = {
    "freedesktop": ("org.freedesktop.Notifications", "/org/freedesktop/Notifications", """<node><interface name="org.freedesktop.Notifications">
        <method name="Notify"><arg direction="in" type="s"/><arg direction="in" type="u"/><arg direction="in" type="s"/><arg direction="in" type="s"/><arg direction="in" type="s"/>
          <arg direction="in" type="as"/><arg direction="in" type="a{sv}"/><arg direction="in" type="i"/><arg direction="out" type="u"/></method>
        <method name="CloseNotification"><arg direction="in" type="u"/></method>
        <method name="GetCapabilities"><arg direction="out" type="as"/></method>
        <method name="GetServerInformation"><arg direction="out" type="s"/><arg direction="out" type="s"/><arg direction="out" type="s"/><arg direction="out" type="s"/></method>
        <signal name="ActionInvoked"><arg type="u"/><arg type="s"/></signal></interface></node>"""),
    "gtk": ("org.gtk.Notifications", "/org/gtk/Notifications", """<node><interface name="org.gtk.Notifications">
        <method name="AddNotification"><arg direction="in" type="s"/><arg direction="in" type="s"/><arg direction="in" type="a{sv}"/></method>
        <method name="RemoveNotification"><arg direction="in" type="s"/><arg direction="in" type="s"/></method></interface></node>"""),
}
NAME, PATH, XML = SERVICES[KIND]
SHOWN = os.path.join(OUT, "shown")
loop = GLib.MainLoop()
bus = Gio.bus_get_sync(Gio.BusType.SESSION, None)
log = open(os.path.join(OUT, "recorded.log"), "w", encoding="utf-8")
failures = []
got = []
clicked = []
told = []


def check(what, holds, found=""):
    print(("ok   " if holds else "FAIL ") + what + ("" if holds else f": {found}"), file=log, flush=True)
    if not holds:
        failures.append(what)


def shown():
    if not os.path.exists(SHOWN):
        return []
    with open(SHOWN, encoding="utf-8") as lines:
        return lines.read().split()


def on_call(connection, sender, path, interface, method, parameters, invocation):
    arguments = parameters.unpack()
    if method == "GetCapabilities":
        invocation.return_value(GLib.Variant("(as)", (["body", "actions"],)))
    elif method == "GetServerInformation":
        invocation.return_value(GLib.Variant("(ssss)", ("recorder", "saffron", "1", "1.2")))
    elif method == "Notify":
        invocation.return_value(GLib.Variant("(u)", (7,)))
        _, _, icon, summary, body, actions, hints, _ = arguments
        got.append(summary)
        come(sender, dict(title=summary, body=body, urgency=hints.get("urgency"), app=hints.get("desktop-entry"), said=repr(arguments), default="default" in actions[::2]))
    elif method == "AddNotification":
        invocation.return_value(None)
        app, thread, notification = arguments
        got.append(thread)
        come(sender, dict(title=notification.get("title"), body=notification.get("body"), urgency=notification.get("priority"), app=app, said=repr(notification),
                                         default=notification.get("default-action") == "app.open-thread", target=notification.get("default-action-target"), id=thread))
    else:
        invocation.return_value(None)


def call(owner, path, interface, method, parameters, reply=None):
    return bus.call_sync(owner, path, interface, method, parameters, GLib.VariantType(reply) if reply else None, Gio.DBusCallFlags.NONE, 10000, None).unpack()


def activate(owner, path, action, targets):
    call(owner, path, "org.gtk.Actions", "Activate", GLib.Variant("(sava{sv})", (action, targets, {})))


def come(owner, notification):
    told.append((owner, notification))
    GLib.idle_add(step)


def step(*_):
    """The notification is in and the window has left the thread, whichever is first: look. After the click: the thread is shown."""
    lines = shown()
    threads = [line for line in lines if line != "other"]
    if clicked and len(lines) > len(clicked[0]) and loop.is_running():
        check("a click opens the thread the notification is about", lines == clicked[0] + threads[:1] and threads[0] == told[0][1].get("id", threads[0]), lines)
        loop.quit()
    elif not clicked and told and threads and lines[-1] == "other":
        clicked.append(lines)
        look(*told[0])
    return False


def look(owner, notification):
    check("one notification came", len(got) == 1, got)
    check("its title is the app's name, as the thread has no short title", notification["title"] in ("Saffron", "Saffron Dev"), notification["title"])
    check("its body is the kind's sentence", notification["body"] == "Finished", notification["body"])
    check("the task is nowhere in it", TASK not in notification["said"], "it is there")
    check("its priority is not raised", notification["urgency"] in (None, 1, "normal"), notification["urgency"])
    check("a click has something to do", notification["default"], "no default action")
    path = "/" + notification["app"].replace(".", "/").replace("-", "_")
    actions = sorted(call(owner, path, "org.gtk.Actions", "List", None, "(as)")[0])
    check("the app has only present and open-thread on the bus", actions == ["open-thread", "present"], actions)
    for wrong in ("", "no thread", "../../etc/passwd", "A" * 32, "0" * 32, "0" * 4096):
        activate(owner, path, "open-thread", [GLib.Variant("s", wrong)])
    # Answered on the app's own main loop, after what came before it.
    call(owner, path, "org.gtk.Actions", "List", None, "(as)")
    check("an id that is no thread's opens nothing", shown() == clicked[0], shown())
    if KIND == "freedesktop":
        bus.emit_signal(owner, PATH, NAME, "ActionInvoked", GLib.Variant("(us)", (7, "default")))
    else:
        activate(owner, path, "open-thread", [GLib.Variant("s", notification["target"])])


def nothing_came():
    check("a notification came, and a click opened its thread", False, f"in {PATIENCE_SECONDS} s: {len(got)} notifications, shown {shown()}")
    loop.quit()


def ready(_connection, _name):
    print("ready", flush=True)


monitor = Gio.File.new_for_path(SHOWN).monitor_file(Gio.FileMonitorFlags.NONE, None)
monitor.connect("changed", step)
bus.register_object(PATH, Gio.DBusNodeInfo.new_for_xml(XML).interfaces[0], on_call, None, None)
Gio.bus_own_name_on_connection(bus, NAME, Gio.BusNameOwnerFlags.DO_NOT_QUEUE, ready, lambda *_: sys.exit("record_notifications: the name is taken"))
GLib.timeout_add_seconds(PATIENCE_SECONDS, nothing_came)
loop.run()
with open(os.path.join(OUT, "verdict"), "w", encoding="utf-8") as verdict:
    verdict.write("failed\n" if failures else "passed\n")
