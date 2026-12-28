#!/usr/bin/env bash
# One selection across a thread (feature 0048), in the real window: drags over hundreds of rows, presses, keys, what is on the clipboard and the primary selection,
# and the pixels (drive_text_selection.py); what the keyboard alone does, and Tab after a press (drive_key_selection.py); cards, dividers and headers (drive_card_selection.py); the Changes panel, a stage's detail,
# a file and a dialog with a field (drive_place_selection.py). At 1440x900 and 960x640 in the three themes, and once with 5,000 items. In the isolated session run-headless.sh
# starts, with a display, a clipboard, a home and a data folder of the run's own: the desktop's clipboard is never read or written.
#
#   scripts/fidelity/check-text-selection.sh <empty out-dir> [Debug]
#
# SIZES and THEMES narrow what runs; LONG=0 leaves out the 5,000 items, THREAD=0 the thread, KEYS=0 the keys, CARDS=0 the cards and PLACES=0 what is beside
# the thread; PLACES="token file" takes those alone. Needs: kwin_x11, xclip, ffmpeg, python3 with numpy.
set -u

fail() { echo "check-text-selection: $*" >&2; exit 1; }

[ $# -ge 1 ] || fail "usage: check-text-selection.sh <empty out-dir> [Debug]"
for tool in xclip kwin_x11; do command -v "$tool" > /dev/null || fail "$tool is not installed"; done
HERE="$(dirname "$(readlink -f "$0")")"
REPO="$(readlink -f "$HERE/../..")"
mkdir -p "$1" || fail "cannot create $1"
OUT="$(readlink -f "$1")"
[ -z "$(ls -A "$OUT")" ] || fail "$OUT is not empty"
export SAFFRON_APP="$REPO/src/Saffron.App.Linux/bin/${2:-Debug}/net11.0/Saffron"
STATUS=0

run() { # name, fixture, size, theme, kind, the drive
  AT="$OUT/$1"
  if ! PRIVATE_HOME=1 GTK_A11Y=atspi WM=kwin_x11 SCREEN_W="${3%x*}" SCREEN_H="${3#*x}" AFTER_READY="python3 '$HERE/${6:-drive_text_selection.py}' \"\$OUT\" $4 $5" \
      "$HERE/run-headless.sh" "$AT" --fidelity-fixture "$2" --theme "$4" > "$AT.log" 2>&1; then
    STATUS=1
  fi
  echo "$1: $(tail -n 1 "$AT.log")"
  grep -e '^FAIL ' -e '^     ' "$AT.log"
  LOGS="$(find "$AT/data" -type d -name logs)"
  if [ -z "$LOGS" ] || [ -z "$(ls -A "$LOGS")" ]; then
    echo "FAIL $1: there is no log to look in"
    STATUS=1
  elif grep -r -q -e "canary-7f3a" -e "Question 0" -e "Answer 0" -e "look-0" "$LOGS"; then
    echo "FAIL $1: a log holds what was selected"
    STATUS=1
  fi
}

for SIZE in ${SIZES:-1440x900 960x640}; do
  for THEME in ${THEMES:-dark light flexoki-dark}; do
    [ "${THREAD:-1}" = 0 ] || run "$SIZE.$THEME" text-selection "$SIZE" "$THEME" short
    [ "${KEYS:-1}" = 0 ] || run "keys.$SIZE.$THEME" text-selection "$SIZE" "$THEME" keys drive_key_selection.py
    [ "${CARDS:-1}" = 0 ] || run "cards.$SIZE.$THEME" text-selection "$SIZE" "$THEME" cards drive_card_selection.py
    [ "${PLACES:-1}" = 0 ] && continue
    [ "${PLACES:-1}" = 1 ] && KINDS="changes stages file token large" || KINDS="$PLACES"
    for PLACE in $KINDS; do
      case "$PLACE" in
        changes) FIXTURE=thread-with-changes ;;
        stages) FIXTURE=stages-open ;;
        file) FIXTURE=file-view ;;
        token) FIXTURE=changes-ws-done-pull-request-token ;;
        large) FIXTURE=changes-20000-lines ;;
        *) fail "no such place: $PLACE" ;;
      esac
      run "$PLACE.$SIZE.$THEME" "$FIXTURE" "$SIZE" "$THEME" "$PLACE" drive_place_selection.py
    done
  done
done
[ "${LONG:-1}" = 0 ] || run long text-selection-long 1440x900 dark long
exit "$STATUS"
