#!/usr/bin/env bash
# Settings, Connections end to end from the keyboard (feature 0040, streams B and C): the real engine and the real connections' servers, with the
# test server of tests/Saffron.Mcp.Tests behind one connection. The home folder and the data folder are the run's own and the keychain is in
# memory, so nothing of the user's is read or written. In the isolated session run-headless.sh starts.
#
#   scripts/fidelity/check-connections.sh <empty out-dir> [Debug]
#
# Runs drive_connections.py's scenarios form, first, second, project, web and import (feature 0042; its web server is on 127.0.0.1 and no other is asked), sign-in, sign-in-twice and sign-out (feature 0043; on the fake: no server is asked and no browser opened), at 1440x900 and at the smallest window, 960x640; then looks on disk: the value
# that was typed is in no file, no log names the connection, its command or its folder, and no server is left running.
# Needs: kwin_x11, at-spi2-core, python3 with gi (Atspi), ffmpeg. SIZES and SCENARIOS narrow what runs; THEME is light, sepia or dark (dark when not given).
set -u

fail() { echo "check-connections: $*" >&2; exit 1; }

[ $# -ge 1 ] || fail "usage: check-connections.sh <empty out-dir> [Debug]"
HERE="$(dirname "$(readlink -f "$0")")"
REPO="$(readlink -f "$HERE/../..")"
mkdir -p "$1" || fail "cannot create $1"
OUT="$(readlink -f "$1")"
CONFIGURATION="${2:-Debug}"
[ -z "$(ls -A "$OUT")" ] || fail "$OUT is not empty"
export SAFFRON_APP="$REPO/src/Saffron.App.Linux/bin/$CONFIGURATION/net11.0/Saffron"
WEB_SERVER="$REPO/tests/Saffron.Mcp.Tests/Servers/web_server.py"
export SERVER="$REPO/tests/Saffron.Mcp.Tests/Servers/server.py"
export SECRET="keyb0ard-typed-secret"
CHANNEL="${CHANNEL:-saffron-dev}"
export SAFFRON_FOLDER=".$CHANNEL"
. "$REPO/scripts/lib/own-session.sh" # left_count: run-headless.sh stops what a run left, and lists it first
STATUS=0

bad() { echo "FAIL $1"; STATUS=1; }

for SIZE in ${SIZES:-1440x900 960x640}; do
  AT="$OUT/$SIZE"
  DATA="$AT/data"
  export SIGNALS="$AT/signals"
  export DRIVE_HOME="$DATA/saffron-fixtures/$CHANNEL/home"
  # What the fixture answers to Open folder. The project's server gets a folder for its signals of its own.
  export PROJECT="$AT/orchard"
  export SAFFRON_LIVE_PICK="$PROJECT"
  export SAFFRON_LIVE_PICK_FILE="$AT/mcp.json"
  export PROJECT_SIGNALS="$AT/signals/orchard"
  mkdir -p "$PROJECT_SIGNALS"
  for SCENARIO in ${SCENARIOS:-form first second project web import sign-in sign-in-twice sign-out}; do
    FIXTURE=engine-connections
    case "$SCENARIO" in
      sign-in) FIXTURE=connections-sign-in-needed ;;
      sign-in-twice) FIXTURE=connections-sign-in-slow ;;
      sign-out) FIXTURE=connections-sign-in-signed-in ;;
    esac
    WEB=""
    if [ "$SCENARIO" = web ]; then
      python3 -I "$WEB_SERVER" "$SIGNALS" &
      WEB=$!
    fi
    if PRIVATE_HOME=1 GTK_A11Y=atspi WM=kwin_x11 SCREEN_W="${SIZE%x*}" SCREEN_H="${SIZE#*x}" SAFFRON_DATA_HOME="$DATA" \
        AFTER_READY="python3 '$HERE/drive_connections.py' \"\$OUT\" $SCENARIO" \
        "$HERE/run-headless.sh" "$AT/$SCENARIO" --fidelity-fixture "$FIXTURE" --theme "${THEME:-dark}" > "$AT/$SCENARIO.log" 2>&1; then
      echo "$SIZE $SCENARIO: $(tail -n 1 "$AT/$SCENARIO.log")"
    else
      echo "$SIZE $SCENARIO: FAILED (see $AT/$SCENARIO.log)"
      STATUS=1
    fi
    grep '^FAIL ' "$AT/$SCENARIO.log"
    LEFT="$(left_count "$AT/$SCENARIO/left" command -F -e "$SIGNALS")"
    if [ "$LEFT" = 0 ]; then echo "ok   $SIZE $SCENARIO: no server is left running"; else bad "$SIZE $SCENARIO: servers left running: $LEFT"; fi
    if [ -n "$WEB" ]; then
      kill "$WEB"
      wait "$WEB" 2> /dev/null
    fi
  done
  LOGS="$DATA/saffron-fixtures/$CHANNEL/logs"
  [ -n "$(ls -A "$LOGS" 2> /dev/null)" ] || bad "$SIZE: there is no log to look in"
  if grep -r -a -q "$SECRET" "$DATA" "$AT"/*/home; then bad "$SIZE: the typed value is in a file"; else echo "ok   $SIZE: the typed value is in no file"; fi
  if grep -r -q -e "server.py" -e '"notes' -e orchard -e "$SIGNALS" -e 127.0.0.1 -e X-Notes-Key -e mcp.json "$LOGS"; then bad "$SIZE: a log names the connection, its command, its folder or its project"; else echo "ok   $SIZE: no log names the connection, its command, its folder or its project"; fi
done
exit "$STATUS"
