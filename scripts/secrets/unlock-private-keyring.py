#!/usr/bin/env python3
"""Unlocks the login collection of the throwaway gnome-keyring on a PRIVATE bus with its throwaway password,
through gnome-keyring's own interface, so no prompt is involved. For check-libsecret-on-bus.sh only: it
refuses to run on the user's session bus.

    python3 -I unlock-private-keyring.py <password>
"""
import os
import sys

import dbus

address = os.environ.get("DBUS_SESSION_BUS_ADDRESS", "")
if not address or "/run/user/" in address:
    sys.exit("refusing: this is not a private bus")

bus = dbus.SessionBus()
service = bus.get_object("org.freedesktop.secrets", "/org/freedesktop/secrets")
_, session = dbus.Interface(service, "org.freedesktop.Secret.Service").OpenSession("plain", dbus.String("", variant_level=1))
keyring = dbus.Interface(service, "org.gnome.keyring.InternalUnsupportedGuiltRiddenInterface")
keyring.UnlockWithMasterPassword(
    dbus.ObjectPath("/org/freedesktop/secrets/collection/login"),
    dbus.Struct((session, dbus.ByteArray(b""), dbus.ByteArray(sys.argv[1].encode()), "text/plain")))
