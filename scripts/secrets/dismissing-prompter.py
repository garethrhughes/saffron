#!/usr/bin/env python3
"""Stands in for gnome-keyring's prompter on a PRIVATE bus and dismisses every prompt, the way a user
pressing Cancel would. From spike S5 (spikes/s5-keychain/fake-prompter.py). Never run on the real session bus:
check-libsecret-on-bus.sh refuses to start it there.

    python3 -I dismissing-prompter.py <log file>
"""
import sys

import dbus
import dbus.mainloop.glib
import dbus.service
from gi.repository import GLib

dbus.mainloop.glib.DBusGMainLoop(set_as_default=True)
bus = dbus.SessionBus()
log = open(sys.argv[1], "a", buffering=1)
INTERFACE = "org.gnome.keyring.internal.Prompter"


class Prompter(dbus.service.Object):
    def _callback(self, sender, path):
        return dbus.Interface(bus.get_object(sender, path), INTERFACE + ".Callback")

    def _answer(self, sender, callback, reply):
        self._callback(sender, callback).PromptReady(
            reply, dbus.Dictionary({}, signature="sv"), "",
            reply_handler=lambda *a: None, error_handler=lambda e: log.write("error\n"))
        return False

    @dbus.service.method(INTERFACE, in_signature="o", sender_keyword="sender")
    def BeginPrompting(self, callback, sender=None):
        log.write("BeginPrompting\n")
        GLib.idle_add(lambda: self._answer(sender, callback, ""))

    @dbus.service.method(INTERFACE, in_signature="osa{sv}s", sender_keyword="sender")
    def PerformPrompt(self, callback, kind, properties, exchange, sender=None):
        log.write("PerformPrompt dismissed\n")
        GLib.idle_add(lambda: self._answer(sender, callback, "no"))

    @dbus.service.method(INTERFACE, in_signature="o", sender_keyword="sender")
    def StopPrompting(self, callback, sender=None):
        log.write("StopPrompting\n")
        GLib.idle_add(lambda: self._callback(sender, callback).PromptDone(
            reply_handler=lambda *a: None, error_handler=lambda e: None) and False)


name = dbus.service.BusName("org.gnome.keyring.SystemPrompter", bus)
Prompter(bus, "/org/gnome/keyring/Prompter")
log.write("prompter ready\n")
GLib.MainLoop().run()
