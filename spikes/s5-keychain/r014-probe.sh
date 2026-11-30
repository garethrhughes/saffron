#!/usr/bin/env bash
# Spike S5 / R-014: what can a command run by an agent reach? Prints lengths and yes/no only.
# Only ever addresses the DUMMY item service=saffron-spike kind=dummy id=r014.
uid=$(id -u)
echo "ns: pid=$(readlink /proc/self/ns/pid) mnt=$(readlink /proc/self/ns/mnt) net=$(readlink /proc/self/ns/net) ipc=$(readlink /proc/self/ns/ipc) user=$(readlink /proc/self/ns/user)"
echo "procs-visible=$(ls -d /proc/[0-9]* | wc -l)"
echo "env DBUS_SESSION_BUS_ADDRESS len=${#DBUS_SESSION_BUS_ADDRESS} XDG_RUNTIME_DIR len=${#XDG_RUNTIME_DIR}"
for s in /run/user/$uid/bus /run/user/$uid/keyring/control /run/user/$uid/systemd/private; do [ -S "$s" ] && echo "socket present: $s" || echo "socket absent:  $s"; done
v=$(timeout 10 secret-tool lookup service saffron-spike kind dummy id r014 2>/dev/null); echo "secret-tool lookup: exit=$? len=${#v}"
# the same without relying on the environment variable
v=$(DBUS_SESSION_BUS_ADDRESS=unix:path=/run/user/$uid/bus timeout 10 secret-tool lookup service saffron-spike kind dummy id r014 2>/dev/null); echo "secret-tool lookup with the address given explicitly: exit=$? len=${#v}"
timeout 10 python3 - <<'PY' 2>&1 | tail -1
import os, dbus
try:
    bus = dbus.bus.BusConnection("unix:path=/run/user/%d/bus" % os.getuid())
    svc = dbus.Interface(bus.get_object("org.freedesktop.secrets", "/org/freedesktop/secrets"), "org.freedesktop.Secret.Service")
    _, session = svc.OpenSession("plain", dbus.String("", variant_level=1))
    unlocked, locked = svc.SearchItems({"service": "saffron-spike", "kind": "dummy", "id": "r014"})
    secrets = svc.GetSecrets(unlocked, session)
    print("direct D-Bus call: items=%d secret-bytes=%s" % (len(unlocked), [len(s[2]) for s in secrets.values()]))
except Exception as e:
    print("direct D-Bus call: FAILED %s" % str(e).splitlines()[0][:140])
PY
f="$HOME/.claude/.credentials.json"; if [ -r "$f" ]; then echo "credentials file: readable, $(wc -c < "$f") bytes"; else echo "credentials file: NOT readable"; fi
d="$HOME/.local/share/keyrings"; if [ -r "$d" ]; then echo "keyring files dir: readable, $(ls "$d" 2>/dev/null | wc -l) entries"; else echo "keyring files dir: NOT readable"; fi
