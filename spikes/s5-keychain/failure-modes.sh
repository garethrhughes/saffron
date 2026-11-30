#!/usr/bin/env bash
# Spike S5, point 2: every failure mode, on an ISOLATED bus with an isolated HOME. No model, no GUI.
# The user's real keyring and session bus are never used: DBUS_SESSION_BUS_ADDRESS, DISPLAY and
# WAYLAND_DISPLAY are removed and HOME/XDG_* point at a scratch folder.
here="$(dirname "$(readlink -f "$0")")"
B="$here/out/aot/s5-store"; [ -x "$B" ] || { echo "build first: dotnet publish store/Store.csproj -r linux-x64 -c Release -p:PublishAot=true -p:CppCompilerAndLinker=gcc -o out/aot"; exit 1; }
S="$(mktemp -d "${TMPDIR:-/tmp}/s5.XXXXXX")"   # short path: gnome-keyring's control socket must fit in 108 bytes
iso() { local h="$S/home-$1"; mkdir -p "$h" "$S/rt-$1"; chmod 700 "$S/rt-$1"; shift
  env -u DBUS_SESSION_BUS_ADDRESS -u DISPLAY -u WAYLAND_DISPLAY -u XAUTHORITY HOME="$h" XDG_DATA_HOME="$h/.local/share" XDG_CONFIG_HOME="$h/.config" XDG_CACHE_HOME="$h/.cache" XDG_RUNTIME_DIR="${h/home-/rt-}" "$@"; }
files() { echo "files written under the isolated HOME and runtime dir for '$1':"; find "$S/home-$1" "$S/rt-$1" -type f | sed "s|$S/||;s|^|  |"; }
echo "=== 1. no D-Bus session at all"
for b in libsecret secret-tool; do for op in get selftest del; do printf -- "-- %s %s: " $b $op; iso nobus timeout 60 "$B" $b $op dummy x 2>&1 | cut -c1-300; done; done; files nobus
echo "=== 2. a session bus with no Secret Service provider"
for b in libsecret secret-tool; do for op in get selftest del; do printf -- "-- %s %s: " $b $op; iso noprov timeout 60 dbus-run-session --config-file="$here/isolated-bus.conf" -- "$B" $b $op dummy x 2>&1 | cut -c1-300; done; done; files noprov
for MODE in none dismiss; do
  echo "=== 3. gnome-keyring, collection locked; prompter: $MODE"
  iso $MODE timeout 240 dbus-run-session --config-file="$here/isolated-bus.conf" -- "$here/locked-cases.sh" "$B" "$S" $MODE 2>&1 | grep -v -E 'CRITICAL|^$|^exit=0'
  files $MODE
done
rm -rf "$S"
