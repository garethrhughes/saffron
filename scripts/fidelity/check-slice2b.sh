#!/usr/bin/env bash
# Slice 2b's UI evidence that needs more than element boxes (feature 0003, sections 6.2 and 6.3; AC-1, AC-4).
# Everything runs in the isolated session run-headless.sh starts: Xvfb, a private bus, no Wayland display.
# Synthetic input goes to that X display only; nothing is shown on, or sent to, the desktop it is run from.
#
#   scripts/fidelity/check-slice2b.sh <empty out-dir> [Debug|Release]
#
# Writes under <out-dir>:
#   <scenario>/     AT-SPI roles and names of the waiting row, the approval card, its command box and buttons, and
#                   each answer from the keyboard (drive.json): allow, always, deny-note, enter-empty, queue,
#                   no-offer, connection, names and connection-long (feature 0039), connection-read (feature 0047, +show, +wheel, +row and +min its forms), box
#                   and box-new (the message boxes, issues #83 and #84), press, action and commit (feature 0041, D-37:
#                   what a second click must never do; +late, +keys and +min are their forms) (scripts/fidelity/drive_slice2b.py says what each checks)
#   captures/       the slice 2b fixtures in every theme at 2x, for the review by eye against
#                   docs/design/reference/WsApproval.*.png                               (<fixture>.<theme>.png)
# The geometry of WsApproval is checked by check-geometry.sh. Needs: kwin_x11, at-spi2-core, python3 with gi
# (Atspi), xwininfo, ffmpeg. Environment: PARTS narrows what runs (space-separated scenario names and captures).
set -u

fail() { echo "check-slice2b: $*" >&2; exit 1; }

[ $# -ge 1 ] || fail "usage: check-slice2b.sh <empty out-dir> [Debug|Release]"
HERE="$(dirname "$(readlink -f "$0")")"
REPO="$(readlink -f "$HERE/../..")"
mkdir -p "$1" || fail "cannot create $1"
OUT="$(readlink -f "$1")"
CONFIGURATION="${2:-Debug}"
[ -z "$(ls -A "$OUT")" ] || fail "$OUT is not empty"
export SAFFRON_APP="$REPO/src/Saffron.App.Linux/bin/$CONFIGURATION/net11.0/Saffron"
PARTS="${PARTS:-allow always deny-note enter-empty queue no-offer connection names connection-long connection-read connection-read+show connection-read+wheel connection-read+row connection-read+min connection-read+show+min connection-read+wheel+min connection-read+row+min box box-new press press+late press+min action commit commit+late commit+keys commit+min captures}"
STATUS=0

has() { case " $PARTS " in *" $1 "*) return 0 ;; *) return 1 ;; esac; }

fixture_of() {
  case "$1" in
    queue) echo "two-waiting" ;;
    connection|names) echo "waiting-connection" ;;
    connection-long) echo "waiting-connection-long" ;;
    connection-read*) echo "waiting-connection-numbered" ;;
    press*) echo "two-waiting" ;;
    commit*) echo "changes-ws-done" ;;
    box) echo "message-box" ;;
    box-new) echo "message-box-new-thread" ;;
    no-offer) echo "waiting-approval-no-offer" ;;
    *) echo "waiting-approval" ;;
  esac
  return 0
}

drive() {
  # connection-long and the +min forms are drawn in the smallest window the app has, 960 by 640: a screen of that size.
  local width=1700 height=1100
  case "$1" in connection-long|*+min) width=960 height=640 ;; esac
  case "$1" in connection-read|connection-read+show|connection-read+wheel|connection-read+row) width=1440 height=900 ;; esac
  # connection needs a card that doesn't fit: one that is in view whole has been seen, and may be answered at once.
  case "$1" in connection) width=1200 height=760 ;; esac
  GTK_A11Y=atspi WM=kwin_x11 SCREEN_W="$width" SCREEN_H="$height" \
    AFTER_READY="python3 '$HERE/drive_slice2b.py' \"\$OUT\" $1" \
    "$HERE/run-headless.sh" "$OUT/$1" --fidelity-fixture "$(fixture_of "$1")" --theme dark > "$OUT/$1.log" 2>&1
}

for SCENARIO in allow always deny-note enter-empty queue no-offer connection names connection-long connection-read connection-read+show connection-read+wheel connection-read+row connection-read+min connection-read+show+min connection-read+wheel+min connection-read+row+min box box-new press press+late press+min action commit commit+late commit+keys commit+min; do
  if has "$SCENARIO"; then
    if drive "$SCENARIO"; then
      echo "$SCENARIO: $(tail -n 1 "$OUT/$SCENARIO.log")"
    else
      echo "$SCENARIO: FAILED"
      STATUS=1
    fi
    grep -E '^FAIL ' "$OUT/$SCENARIO.log"
  fi
done

if has captures; then
  mkdir -p "$OUT/captures/run"
  for FIXTURE in ${FIXTURES:-waiting-approval waiting-approval-no-offer two-waiting}; do
    for THEME in ${THEMES:-dark light flexoki-dark}; do
      RUN="$OUT/captures/run/$FIXTURE.$THEME"
      if SCREEN_W=2880 SCREEN_H=1800 GDK_SCALE=2 "$HERE/run-headless.sh" "$RUN" --fidelity-fixture "$FIXTURE" --theme "$THEME" > "$RUN.log" 2>&1; then
        cp "$RUN/screen.png" "$OUT/captures/$FIXTURE.$THEME.png"
      else
        echo "captures: $FIXTURE $THEME did not produce a capture (see $RUN/app.log)"
        STATUS=1
      fi
    done
  done
  echo "captures: $(find "$OUT/captures" -maxdepth 1 -name '*.png' | wc -l) images in $OUT/captures"
fi
exit "$STATUS"
