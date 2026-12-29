#!/usr/bin/env bash
# The user's shells in the terminal drawer end to end (feature 0045, stream C), on made-up shells that write down what reaches them (drive_shell_page.py says what is done). Above all: that nothing
# but the user's own press or key gives a shell the keyboard, or takes it from one. In the isolated session run-headless.sh starts, with a display, a clipboard, a home and a data folder of the run's own.
#
#   scripts/fidelity/check-shell-page.sh <empty out-dir> [Debug]
#
# At 1440x900 and at the smallest window, 960x640. Then no log may hold what was typed, pasted, selected or shown.
# Needs: kwin_x11, at-spi2-core, python3 with gi (Atspi), ffmpeg, xclip, setxkbmap. SIZES narrows what runs; THEME is light, flexoki-dark or dark (dark when not given).
set -u

fail() { echo "check-shell-page: $*" >&2; exit 1; }

[ $# -ge 1 ] || fail "usage: check-shell-page.sh <empty out-dir> [Debug]"
for tool in xclip setxkbmap; do command -v "$tool" > /dev/null || fail "$tool is not installed"; done
HERE="$(dirname "$(readlink -f "$0")")"
REPO="$(readlink -f "$HERE/../..")"
mkdir -p "$1" || fail "cannot create $1"
OUT="$(readlink -f "$1")"
[ -z "$(ls -A "$OUT")" ] || fail "$OUT is not empty"
export SAFFRON_APP="$REPO/src/Saffron.App.Linux/bin/${2:-Debug}/net11.0/Saffron"
export GTK_IM_MODULE="${GTK_IM_MODULE:-gtk-im-context-simple}"
STATUS=0

# Three short runs of their own: in "last" the only shell ends under a dialog, in "away" a dialog opens while the window is at the back, in
# "whole" the changes fill the window and Settings lies over the thread (feature 0050): no shell that isn't shown gets a key.
for NAME in $(for SIZE in ${SIZES:-1440x900 960x640}; do echo "$SIZE $SIZE.last $SIZE.away $SIZE.whole"; done); do
  SIZE="${NAME%%.*}"
  KIND="${NAME#"$SIZE"}"
  AT="$OUT/$NAME"
  PRIVATE_HOME=1 GTK_A11Y=atspi WM=kwin_x11 SCREEN_W="${SIZE%x*}" SCREEN_H="${SIZE#*x}" AFTER_READY="python3 '$HERE/drive_shell_page.py' \"\$OUT\" ${KIND#.}" \
      "$HERE/run-headless.sh" "$AT" --fidelity-fixture shell-page-live --theme "${THEME:-dark}" > "$AT.log" 2>&1
  if grep -q '^all [0-9]* checks passed$' "$AT.log"; then
    echo "$NAME: $(grep '^all ' "$AT.log")"
  else
    echo "$NAME: FAILED (see $AT.log)"
    STATUS=1
  fi
  grep '^FAIL ' "$AT.log"
  LOGS="$(find "$AT/data" -type d -name logs)"
  if [ -z "$LOGS" ] || [ -z "$(ls -A "$LOGS")" ]; then
    echo "FAIL $NAME: there is no log to look in"
    STATUS=1
  elif grep -r -q -e "zqpasted" -e "session.ts" -e "npm test" -e "orchard" -e "vim" -e "sudo" -e "provider-interface" "$LOGS" "$AT/app.log"; then
    echo "FAIL $NAME: a log holds what was typed, pasted, selected or shown, a folder or a program's name"
    STATUS=1
  else
    echo "ok   $NAME: no log holds what was typed, pasted, selected or shown, a folder or a program's name"
  fi
done
exit "$STATUS"
