#!/usr/bin/env bash
# The terminal drawer end to end, by pointer and then by keys alone (feature 0044): the terminal-live fixture, whose command begins and ends when
# drive_terminal.py types a word; and once with a card that waits under the maximised drawer, at the end of a thread of 300 rows more, and once with one higher than the thread can be in the smallest window, and once with one higher than any window. In the isolated session run-headless.sh starts, with a home and a data folder of the run's own.
#
#   scripts/fidelity/check-terminal.sh <empty out-dir> [Debug]
#
# At 1440x900 and at the smallest window, 960x640. Then no log may hold the command, a line of its output or a word of the message.
# Needs: kwin_x11, at-spi2-core, python3 with gi (Atspi), ffmpeg, xclip. SIZES and SCENARIOS narrow what runs; THEME is light, flexoki-dark or dark (dark when not given).
set -u

fail() { echo "check-terminal: $*" >&2; exit 1; }

[ $# -ge 1 ] || fail "usage: check-terminal.sh <empty out-dir> [Debug]"
command -v xclip > /dev/null || fail "xclip is not installed"
HERE="$(dirname "$(readlink -f "$0")")"
REPO="$(readlink -f "$HERE/../..")"
mkdir -p "$1" || fail "cannot create $1"
OUT="$(readlink -f "$1")"
CONFIGURATION="${2:-Debug}"
[ -z "$(ls -A "$OUT")" ] || fail "$OUT is not empty"
export SAFFRON_APP="$REPO/src/Saffron.App.Linux/bin/$CONFIGURATION/net11.0/Saffron"
STATUS=0

for SIZE in ${SIZES:-1440x900 960x640}; do
  for SCENARIO in ${SCENARIOS:-pointer keys waiting tall unseen leaving}; do
    FIXTURE=terminal-live
    [ "$SCENARIO" = waiting ] && FIXTURE=terminal-waiting-long
    [ "$SCENARIO" = leaving ] && FIXTURE=terminal-waiting-long
    [ "$SCENARIO" = tall ] && FIXTURE=terminal-waiting-tall
    [ "$SCENARIO" = unseen ] && FIXTURE=terminal-waiting-unseen
    AT="$OUT/$SIZE/$SCENARIO"
    mkdir -p "$OUT/$SIZE"
    if PRIVATE_HOME=1 GTK_A11Y=atspi WM=kwin_x11 SCREEN_W="${SIZE%x*}" SCREEN_H="${SIZE#*x}" \
        AFTER_READY="python3 '$HERE/drive_terminal.py' \"\$OUT\" $SCENARIO" \
        "$HERE/run-headless.sh" "$AT" --fidelity-fixture "$FIXTURE" --theme "${THEME:-dark}" > "$AT.log" 2>&1; then
      echo "$SIZE $SCENARIO: $(tail -n 1 "$AT.log")"
    else
      echo "$SIZE $SCENARIO: FAILED (see $AT.log)"
      STATUS=1
    fi
    grep '^FAIL ' "$AT.log"
    LOGS="$(find "$AT/data" -type d -name logs)"
    if [ -z "$LOGS" ] || [ -z "$(ls -A "$LOGS")" ]; then
      echo "FAIL $SIZE $SCENARIO: there is no log to look in"
      STATUS=1
    elif grep -r -q -e "npm test" -e "test/case" -e "exited with code" "$LOGS"; then
      echo "FAIL $SIZE $SCENARIO: a log holds the command or its output"
      STATUS=1
    else
      echo "ok   $SIZE $SCENARIO: no log holds the command or its output"
    fi
  done
done
exit "$STATUS"
