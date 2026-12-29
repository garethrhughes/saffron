#!/usr/bin/env bash
# The desktop's notifications from the real Linux head (feature 0049, AC-4): the terminal-engine fixture (the production engine and notifier, a
# scripted provider, an in-memory secret store) in the isolated session run-headless.sh starts, on a private session bus. record_notifications.py
# stands on that bus where the desktop's own service would, once as org.freedesktop.Notifications and once as org.gtk.Notifications, which GLib
# prefers when it is there. A thread with a made-up task finishes while the window doesn't have the focus.
#
#   scripts/fidelity/check-notifications.sh <empty out-dir> [Debug]
#
# Never on the user's own session bus. Whatever can't run is a failure, never a skip.
# Needs: xvfb, dbus-daemon, ffmpeg, xwd, python3 with gi (Gio).
set -u

fail() { echo "check-notifications: $*" >&2; exit 1; }

[ $# -ge 1 ] || fail "usage: check-notifications.sh <empty out-dir> [Debug]"
HERE="$(dirname "$(readlink -f "$0")")"
REPO="$(readlink -f "$HERE/../..")"
mkdir -p "$1" || fail "cannot create $1"
OUT="$(readlink -f "$1")"
CONFIGURATION="${2:-Debug}"
[ -z "$(ls -A "$OUT")" ] || fail "$OUT is not empty"
export SAFFRON_APP="$REPO/src/Saffron.App.Linux/bin/$CONFIGURATION/net11.0/Saffron"
[ -x "$SAFFRON_APP" ] || fail "$SAFFRON_APP is not built"
python3 -c 'from gi.repository import Gio' || fail "python3 with gi is not installed"

# Outside every repository, and short enough for the hub's socket.
ROOT="$(mktemp -d /var/tmp/saffron-nt-XXXXXXXX)" || fail "cannot make a folder"
trap 'rm -rf "$ROOT"' EXIT
STATUS=0
export SAFFRON_FIDELITY_NOTIFY="A made-up task that no notification may show"
for SERVICE in freedesktop gtk; do
  export SAFFRON_SCRIPTED_TURNS="$ROOT/$SERVICE-turns"
  mkdir -p "$SAFFRON_SCRIPTED_TURNS"
  if PRIVATE_HOME=1 SAFFRON_DATA_HOME="$ROOT/$SERVICE-data" \
      BEFORE_APP="mkfifo \"\$OUT/verdict\" && exec python3 '$HERE/record_notifications.py' $SERVICE \"\$OUT\"" \
      AFTER_READY='read -r -t 90 VERDICT <> "$OUT/verdict"; [ "$VERDICT" = passed ]' \
      "$HERE/run-headless.sh" "$ROOT/$SERVICE" --fidelity-fixture terminal-engine --theme dark > "$OUT/$SERVICE.log" 2>&1; then
    echo "ok   $SERVICE"
  else
    echo "FAIL $SERVICE"
    STATUS=1
  fi
  cp "$ROOT/$SERVICE/recorded.log" "$OUT/$SERVICE.recorded.log" 2> /dev/null && cat "$OUT/$SERVICE.recorded.log"
  cp "$ROOT/$SERVICE/app.log" "$OUT/$SERVICE.app.log" 2> /dev/null
  cat "$ROOT/$SERVICE-data"/saffron-fixtures/*/logs/* > "$OUT/$SERVICE.saffron.log" 2> /dev/null
  [ -s "$OUT/$SERVICE.saffron.log" ] || { echo "FAIL $SERVICE: no log to check"; STATUS=1; }
  grep -h -o '"@mt":"[^"]*otification[^}]*' "$OUT/$SERVICE.saffron.log"
  if grep -q "made-up task" "$OUT/$SERVICE.saffron.log"; then echo "FAIL $SERVICE: a log holds the task"; STATUS=1; fi
done
exit "$STATUS"
