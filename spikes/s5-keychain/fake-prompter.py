#!/usr/bin/env python3
# Spike S5: stands in for gnome-keyring's prompter on an ISOLATED bus and dismisses every prompt,
# the way a user pressing Cancel would. Never run on the real session bus.
import sys, dbus, dbus.service, dbus.mainloop.glib
from gi.repository import GLib
dbus.mainloop.glib.DBusGMainLoop(set_as_default=True)
bus = dbus.SessionBus()
log = open(sys.argv[1], "a", buffering=1)
class Prompter(dbus.service.Object):
    I = "org.gnome.keyring.internal.Prompter"
    def _cb(self, sender, path): return dbus.Interface(bus.get_object(sender, path), self.I + ".Callback")
    @dbus.service.method(I, in_signature="o", sender_keyword="sender")
    def BeginPrompting(self, callback, sender=None):
        log.write("BeginPrompting\n")
        GLib.idle_add(lambda: self._cb(sender, callback).PromptReady("", dbus.Dictionary({}, signature="sv"), "", reply_handler=lambda *a: None, error_handler=lambda e: log.write("err %s\n" % e)) and False)
    @dbus.service.method(I, in_signature="osa{sv}s", sender_keyword="sender")
    def PerformPrompt(self, callback, kind, properties, exchange, sender=None):
        log.write("PerformPrompt type=%s -> dismissing\n" % kind)
        GLib.idle_add(lambda: self._cb(sender, callback).PromptReady("no", dbus.Dictionary({}, signature="sv"), "", reply_handler=lambda *a: None, error_handler=lambda e: log.write("err %s\n" % e)) and False)
    @dbus.service.method(I, in_signature="o", sender_keyword="sender")
    def StopPrompting(self, callback, sender=None):
        log.write("StopPrompting\n")
        GLib.idle_add(lambda: self._cb(sender, callback).PromptDone(reply_handler=lambda *a: None, error_handler=lambda e: None) and False)
name = dbus.service.BusName("org.gnome.keyring.SystemPrompter", bus)
Prompter(bus, "/org/gnome/keyring/Prompter")
log.write("prompter ready\n")
GLib.MainLoop().run()
