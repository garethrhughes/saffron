#!/usr/bin/env bash
# A shell's view end to end (feature 0045, stream B), on a made-up shell in the terminal drawer: keys, a dead key, the clipboard, the mouse, a screen reader, a resize (drive_shell.py); then that
# its text is where the frame has it, and that
# views made and let go of leave nothing. In the isolated session run-headless.sh starts, with a display, a clipboard, a home and a data folder of the run's own.
#
#   scripts/fidelity/check-shell.sh <empty out-dir> [Debug]
#
# Needs: kwin_x11, at-spi2-core, python3 with gi (Atspi), ffmpeg, xclip, setxkbmap. GTK's own input method is used, so that a run is the same whatever is installed; GTK_IM_MODULE names another. SIZES narrows what runs; THEME is light, flexoki-dark or dark (dark when not given).
set -u

fail() { echo "check-shell: $*" >&2; exit 1; }

[ $# -ge 1 ] || fail "usage: check-shell.sh <empty out-dir> [Debug]"
for tool in xclip setxkbmap; do command -v "$tool" > /dev/null || fail "$tool is not installed"; done
HERE="$(dirname "$(readlink -f "$0")")"
REPO="$(readlink -f "$HERE/../..")"
mkdir -p "$1" || fail "cannot create $1"
OUT="$(readlink -f "$1")"
[ -z "$(ls -A "$OUT")" ] || fail "$OUT is not empty"
export SAFFRON_APP="$REPO/src/Saffron.App.Linux/bin/${2:-Debug}/net11.0/Saffron"
export GTK_IM_MODULE="${GTK_IM_MODULE:-gtk-im-context-simple}"
STATUS=0

for SIZE in ${SIZES:-1440x900 960x640}; do
  AT="$OUT/$SIZE"
  if PRIVATE_HOME=1 GTK_A11Y=atspi WM=kwin_x11 SCREEN_W="${SIZE%x*}" SCREEN_H="${SIZE#*x}" AFTER_READY="python3 '$HERE/drive_shell.py' \"\$OUT\"" \
      "$HERE/run-headless.sh" "$AT" --fidelity-fixture shell-live --theme "${THEME:-dark}" > "$AT.log" 2>&1; then
    echo "$SIZE: $(tail -n 1 "$AT.log")"
  else
    echo "$SIZE: FAILED (see $AT.log)"
    STATUS=1
  fi
  grep '^FAIL ' "$AT.log"
  LOGS="$(find "$AT/data" -type d -name logs)"
  if [ -z "$LOGS" ] || [ -z "$(ls -A "$LOGS")" ]; then
    echo "FAIL $SIZE: there is no log to look in"
    STATUS=1
  elif grep -r -q -e "echo one" -e "in the middle" -e "what was selected" -e "session.ts" "$LOGS"; then
    echo "FAIL $SIZE: a log holds what was typed, pasted or shown"
    STATUS=1
  else
    echo "ok   $SIZE: no log holds what was typed, pasted or shown"
  fi
done

# The frame's rows where the frame has them, and every look a row can have drawn without a failure.
for FIXTURE in shell shell-looks; do
  AT="$OUT/$FIXTURE"
  if ! PRIVATE_HOME=1 WM=kwin_x11 "$HERE/run-headless.sh" "$AT" --fidelity-fixture "$FIXTURE" --theme "${THEME:-dark}" > "$AT.log" 2>&1; then
    echo "FAIL $FIXTURE: it did not come up (see $AT.log)"
    STATUS=1
  elif grep -r -q "Drawing a shell failed" "$AT/data"; then
    echo "FAIL $FIXTURE: something in it could not be drawn"
    STATUS=1
  else
    echo "ok   $FIXTURE: all of it is drawn"
  fi
done
python3 "$HERE/shell_text.py" "$OUT/shell" "${THEME:-dark}" || STATUS=1

WAIT='for _ in $(seq 1 600); do [ -s "$OUT/leaks" ] && exit 0; kill -0 "$APP_PID" || exit 1; sleep 0.1; done; exit 1'
PRIVATE_HOME=1 GTK_A11Y=atspi WM=kwin_x11 AFTER_READY="$WAIT" "$HERE/run-headless.sh" "$OUT/leaks" --fidelity-fixture shell-leaks > "$OUT/leaks.log" 2>&1
if grep -q "alive 0 watched 0 widgets 0" "$OUT/leaks/leaks" 2> /dev/null; then
  echo "ok   leaks: $(cat "$OUT/leaks/leaks")"
else
  echo "FAIL leaks: $(cat "$OUT/leaks/leaks" 2> /dev/null)"
  STATUS=1
fi
exit "$STATUS"
