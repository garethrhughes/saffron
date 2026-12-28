#!/usr/bin/env bash
# The Commit panel from the keyboard (feature 0047, round B, AC-4), on the fake: nothing is committed, pushed or opened anywhere, no server is asked and no
# browser opened. In the isolated session run-headless.sh starts, with a home and a data folder of the run's own.
#
#   scripts/fidelity/check-commit-panel.sh <empty out-dir> [Debug]
#
# Runs drive_commit_panel.py's scenarios panel, rule, hooks, request, full and fullhooks at 1440x900 and at the smallest window, 960x640.
# Needs: kwin_x11, at-spi2-core, python3 with gi (Atspi), ffmpeg. SIZES and SCENARIOS narrow what runs; THEME is light, flexoki-dark or dark (dark when not given).
set -u

fail() { echo "check-commit-panel: $*" >&2; exit 1; }

[ $# -ge 1 ] || fail "usage: check-commit-panel.sh <empty out-dir> [Debug]"
HERE="$(dirname "$(readlink -f "$0")")"
REPO="$(readlink -f "$HERE/../..")"
mkdir -p "$1" || fail "cannot create $1"
OUT="$(readlink -f "$1")"
[ -z "$(ls -A "$OUT")" ] || fail "$OUT is not empty"
export SAFFRON_APP="$REPO/src/Saffron.App.Linux/bin/${2:-Debug}/net11.0/Saffron"
STATUS=0

for SIZE in ${SIZES:-1440x900 960x640}; do
  mkdir -p "$OUT/$SIZE"
  for SCENARIO in ${SCENARIOS:-panel rule hooks request full fullhooks}; do
    case "$SCENARIO" in
      panel) FIXTURE=changes-ws-done ;;
      rule) FIXTURE=changes-ws-done-rule ;;
      hooks) FIXTURE=changes-ws-done-hooks ;;
      request) FIXTURE=changes-ws-done-pull-request ;;
      full) FIXTURE=changes-ws-done-warnings-stop-full ;;
      fullhooks) FIXTURE=changes-ws-done-warnings-stop-hooks ;;
      *) fail "there is no scenario $SCENARIO" ;;
    esac
    AT="$OUT/$SIZE/$SCENARIO"
    if PRIVATE_HOME=1 GTK_A11Y=atspi WM=kwin_x11 SCREEN_W="${SIZE%x*}" SCREEN_H="${SIZE#*x}" AFTER_READY="python3 '$HERE/drive_commit_panel.py' \"\$OUT\" $SCENARIO" \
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
