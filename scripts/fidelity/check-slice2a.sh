#!/usr/bin/env bash
# Slice 2a's evidence that needs more than element boxes (feature 0002, sections 6.2 and 6.3; AC-23, AC-24).
# Everything runs in the isolated session run-headless.sh starts: Xvfb, a private bus, no Wayland display.
# Synthetic input goes to that X display only; nothing is shown on, or sent to, the desktop it is run from.
#
#   scripts/fidelity/check-slice2a.sh <empty out-dir> [Debug|Release]
#
# Writes under <out-dir>:
#   retry/, stop/   AT-SPI roles and names of the tool rows and the failure card, and Retry from here (Enter)
#                   and Stop the thread (Space) from the keyboard, on failed-after-tools   (drive.json)
#   captures/       the slice 2a fixtures in every theme at 2x, for the review by eye against
#                   docs/design/reference/Main.*.png and WsFailed.*.png (M8)             (<fixture>.<theme>.png)
# The geometry of WsFailed is checked by check-geometry.sh. Needs: kwin_x11, at-spi2-core, python3 with gi
# (Atspi), xwininfo, ffmpeg. Environment: PARTS narrows what runs (space-separated: retry stop captures).
set -u

fail() { echo "check-slice2a: $*" >&2; exit 1; }

[ $# -ge 1 ] || fail "usage: check-slice2a.sh <empty out-dir> [Debug|Release]"
HERE="$(dirname "$(readlink -f "$0")")"
REPO="$(readlink -f "$HERE/../..")"
mkdir -p "$1" || fail "cannot create $1"
OUT="$(readlink -f "$1")"
CONFIGURATION="${2:-Debug}"
[ -z "$(ls -A "$OUT")" ] || fail "$OUT is not empty"
export SAFFRON_APP="$REPO/src/Saffron.App.Linux/bin/$CONFIGURATION/net11.0/Saffron"
PARTS="${PARTS:-retry stop captures}"
STATUS=0

has() { case " $PARTS " in *" $1 "*) return 0 ;; *) return 1 ;; esac; }

drive() {
  GTK_A11Y=atspi WM=kwin_x11 SCREEN_W=1700 SCREEN_H=1100 \
    AFTER_READY="python3 '$HERE/drive_slice2a.py' \"\$OUT\" $1" \
    "$HERE/run-headless.sh" "$OUT/$1" --fidelity-fixture failed-after-tools --theme dark > "$OUT/$1.log" 2>&1
}

for SCENARIO in retry stop; do
  if has "$SCENARIO"; then
    if drive "$SCENARIO"; then
      echo "$SCENARIO: $(tail -n 1 "$OUT/$SCENARIO.log")"
    else
      echo "$SCENARIO: FAILED"
      STATUS=1
    fi
    grep -E '^(FAIL|OWED) ' "$OUT/$SCENARIO.log"
  fi
done

if has captures; then
  mkdir -p "$OUT/captures/run"
  for FIXTURE in ${FIXTURES:-tools tools-denied failed-after-tools runtime-changed runtime-untested}; do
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
