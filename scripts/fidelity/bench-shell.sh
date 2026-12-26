#!/usr/bin/env bash
# How long GTK's main thread works on a frame of the user's shell (feature 0045, AC-7) when every row of it is another in every frame, plain, coloured, and full of
# characters that take long to lay out (which are made over several frames, TerminalPainter.MostTime), in the terminal drawer at its own height and maximised. In the isolated session run-headless.sh starts. It measures, and fails only when
# a p95 at the drawer's own height, which the budget is for, is over the 16.7 ms of a frame; maximised, and for the marks, it says so. Another build at the same time makes the figures worse: run it on a quiet machine.
#
#   scripts/fidelity/bench-shell.sh <empty out-dir> [Debug]
#
# The time is from the frame clock's before-paint to its after-paint, for 600 frames after 60 to warm up. RENDERER is cairo (the default: GTK then paints on the same thread, so the time has all of it)
# or another of GSK's. SIZES as in check-shell.sh.
set -u

fail() { echo "bench-shell: $*" >&2; exit 1; }

[ $# -ge 1 ] || fail "usage: bench-shell.sh <empty out-dir> [Debug]"
HERE="$(dirname "$(readlink -f "$0")")"
REPO="$(readlink -f "$HERE/../..")"
mkdir -p "$1" || fail "cannot create $1"
OUT="$(readlink -f "$1")"
[ -z "$(ls -A "$OUT")" ] || fail "$OUT is not empty"
export SAFFRON_APP="$REPO/src/Saffron.App.Linux/bin/${2:-Debug}/net11.0/Saffron"
STATUS=0

# The bench writes its file when it has all its frames: wait for that.
WAIT='for _ in $(seq 1 600); do [ -s "$OUT/bench" ] && exit 0; kill -0 "$APP_PID" || exit 1; sleep 0.1; done; exit 1'
for SIZE in ${SIZES:-1440x900}; do
  for FIXTURE in shell-bench-plain shell-bench-coloured shell-bench-marks shell-bench-plain-tall shell-bench-coloured-tall shell-bench-marks-tall; do
    AT="$OUT/$SIZE/$FIXTURE"
    mkdir -p "$OUT/$SIZE"
    if PRIVATE_HOME=1 WM=kwin_x11 GSK_RENDERER="${RENDERER:-cairo}" SCREEN_W="${SIZE%x*}" SCREEN_H="${SIZE#*x}" AFTER_READY="$WAIT" \
        "$HERE/run-headless.sh" "$AT" --fidelity-fixture "$FIXTURE" --theme dark > "$AT.log" 2>&1; then
      echo "$FIXTURE: $(cat "$AT/bench")"
      awk '{ for (i = 1; i <= NF; i++) if ($i == "work") { exit $(i + 4) > 16.7 } }' "$AT/bench" && continue
      case "$FIXTURE" in
        *-tall|*-marks) echo "note $FIXTURE: p95 is over 16.7 ms" ;;
        *) echo "FAIL $FIXTURE: p95 is over 16.7 ms"; STATUS=1 ;;
      esac
    else
      echo "$FIXTURE: FAILED (see $AT.log)"
      STATUS=1
    fi
  done
done
exit "$STATUS"
