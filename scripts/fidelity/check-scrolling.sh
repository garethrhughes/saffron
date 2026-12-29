#!/usr/bin/env bash
# Every list that has more in it than fits, scrolled with a real wheel and real keys in the real window (feature 0050, AC-1 to AC-3): the Changes panel's
# files, the side panel, the agents, a skill's files, the terminal's tabs and the workflow strip; and the panel's own room (AC-5, AC-6 and AC-6a): its edge, the whole
# window, and a request that waits there; all the changed files under each other, read from the first line to the last (AC-13); and a file drawn as a reply is (AC-11). On the fakes, in the isolated session run-headless.sh starts.
#
#   scripts/fidelity/check-scrolling.sh <empty out-dir> [Debug]
#
# At 1440x900 and 960x640. SIZES and SCENARIOS narrow what runs; THEME is dark when not given. Needs: kwin_x11, at-spi2-core, python3 with gi (Atspi), ffmpeg.
set -u

fail() { echo "check-scrolling: $*" >&2; exit 1; }

[ $# -ge 1 ] || fail "usage: check-scrolling.sh <empty out-dir> [Debug]"
HERE="$(dirname "$(readlink -f "$0")")"
REPO="$(readlink -f "$HERE/../..")"
mkdir -p "$1" || fail "cannot create $1"
OUT="$(readlink -f "$1")"
[ -z "$(ls -A "$OUT")" ] || fail "$OUT is not empty"
export SAFFRON_APP="$REPO/src/Saffron.App.Linux/bin/${2:-Debug}/net11.0/Saffron"
STATUS=0

for SIZE in ${SIZES:-1440x900 960x640}; do
  mkdir -p "$OUT/$SIZE"
  for SCENARIO in ${SCENARIOS:-files long bar side agents skill tabs strip edge whole request goes view}; do
    case "$SCENARIO" in
      agents|skill) FIXTURE=skills-more-than-fit ;;
      request) FIXTURE=changes-window ;;
      goes) FIXTURE=changes-request-goes ;;
      long) FIXTURE=changes-many-files ;;
      view) FIXTURE=file-view-formatted ;;
      files|bar|side|tabs|strip|edge|whole) FIXTURE=changes-more-than-fits ;;
      *) fail "there is no scenario $SCENARIO" ;;
    esac
    AT="$OUT/$SIZE/$SCENARIO"
    if SIZE="$SIZE" PRIVATE_HOME=1 GTK_A11Y=atspi WM=kwin_x11 SCREEN_W="${SIZE%x*}" SCREEN_H="${SIZE#*x}" AFTER_READY="python3 '$HERE/drive_scrolling.py' \"\$OUT\" $SCENARIO" \
        "$HERE/run-headless.sh" "$AT" --fidelity-fixture "$FIXTURE" --theme "${THEME:-dark}" > "$AT.log" 2>&1; then
      echo "$SIZE $SCENARIO: $(tail -n 1 "$AT.log")"
    else
      echo "$SIZE $SCENARIO: FAILED (see $AT.log)"
      STATUS=1
    fi
    grep '^FAIL ' "$AT.log"
  done
done
exit "$STATUS"
