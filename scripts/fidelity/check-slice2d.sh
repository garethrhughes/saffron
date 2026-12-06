#!/usr/bin/env bash
# Slice 2d's UI evidence that needs more than element boxes (feature 0005, sections 10.2 to 10.6 and 13; AC-3, AC-6,
# AC-7, AC-9). Everything runs in the isolated session run-headless.sh starts: Xvfb, a private bus, no Wayland
# display. Synthetic input goes to that X display only; nothing is shown on, or sent to, the desktop it is run from.
#
#   scripts/fidelity/check-slice2d.sh <empty out-dir> [Debug|Release]
#
# Writes under <out-dir>:
#   <scenario>/     AT-SPI roles and names and each step from the keyboard (drive.json): toggle, keys, long,
#                   not-recorded, scratchpad, empty (scripts/fidelity/drive_slice2d.py says what each checks)
#   captures/       the nine Changes fixtures in every theme at 2x, for the review by eye against
#                   docs/design/reference/Main.*.png (the file rows and the diff lines have no boxes in the reference;
#                   the states of section 10.2 have no frame), the panel at the minimum window, and three states no
#                   fixture opens on: Whole thread, the second file, keyboard focus on the file list
#                                                                                  (<fixture>[.<state>].<theme>.png)
#   perf/           check V2d-16 on changes-20000-lines: perf.json, printed, not asserted (time to first lines, the
#                   posts to the UI thread while the batches arrive, frame times while scrolling, the 5,000-character
#                   line's box, the 2,000-row file list)
#   real/           only with PARTS=real: the REAL composition (no fixture: the real engine, Saffron's git, the CLI
#                   adapter, libsecret on a throwaway keyring in a private HOME) on a data folder that already holds a
#                   thread with real snapshots, made with saffron-harness (feature 0005, section 14.1). The thread is
#                   opened, Ctrl+Shift+D, the scope switch and a file from the keyboard, read back over AT-SPI. No turn is
#                   started and no token is used. Needs REAL_DATA (the folder given to the harness as --data),
#                   REAL_THREAD (how the thread's title starts), REAL_ROUND and REAL_WHOLE (the rows expected, as
#                   "Modified, README.md|Added, notes/new.txt"), REAL_LINE (one diff line's name, "Added: ...").
# The geometry of the panel's frame, header row and Changes button is checked by check-geometry.sh (Main, MainMinimum).
# Needs: kwin_x11, at-spi2-core, python3 with gi (Atspi), xwininfo, ffmpeg. Environment: PARTS narrows what runs;
# FIXTURES and THEMES narrow the captures; MEASURE_SECONDS sets how long the diff is scrolled (default 6).
set -u

fail() { echo "check-slice2d: $*" >&2; exit 1; }

[ $# -ge 1 ] || fail "usage: check-slice2d.sh <empty out-dir> [Debug|Release]"
HERE="$(dirname "$(readlink -f "$0")")"
REPO="$(readlink -f "$HERE/../..")"
mkdir -p "$1" || fail "cannot create $1"
OUT="$(readlink -f "$1")"
CONFIGURATION="${2:-Debug}"
[ -z "$(ls -A "$OUT")" ] || fail "$OUT is not empty"
export SAFFRON_APP="$REPO/src/Saffron.App.Linux/bin/$CONFIGURATION/net11.0/Saffron"
PARTS="${PARTS:-toggle keys long not-recorded scratchpad empty perf captures}"
STATUS=0

has() { case " $PARTS " in *" $1 "*) return 0 ;; *) return 1 ;; esac; }

fixture_of() {
  case "$1" in
    long) echo "changes-20000-lines" ;;
    not-recorded) echo "changes-not-recorded" ;;
    scratchpad) echo "changes-scratchpad" ;;
    empty) echo "changes-no-changes" ;;
    *) echo "thread-with-changes" ;;
  esac
  return 0
}

drive() {
  GTK_A11Y=atspi WM=kwin_x11 SCREEN_W=1700 SCREEN_H=1100 \
    AFTER_READY="python3 '$HERE/drive_slice2d.py' \"\$OUT\" $1" \
    "$HERE/run-headless.sh" "$OUT/$1" --fidelity-fixture "$(fixture_of "$1")" --theme dark > "$OUT/$1.log" 2>&1
}

for SCENARIO in toggle keys long not-recorded scratchpad empty; do
  if has "$SCENARIO"; then
    if drive "$SCENARIO"; then
      echo "$SCENARIO: $(tail -n 1 "$OUT/$SCENARIO.log")"
    else
      echo "$SCENARIO: FAILED ($(grep -E 'checks passed$' "$OUT/$SCENARIO.log" | tail -n 1))"
      STATUS=1
    fi
    grep -E '^FAIL ' "$OUT/$SCENARIO.log"
  fi
done

if has real; then
  [ -d "${REAL_DATA:-}/${CHANNEL:-saffron-dev}" ] || fail "PARTS=real needs REAL_DATA, a folder saffron-harness was given as --data"
  if GTK_A11Y=atspi WM=kwin_x11 SCREEN_W=1700 SCREEN_H=1100 PRIVATE_HOME=1 KEYRING=1 SAFFRON_DATA_HOME="$REAL_DATA" \
      AFTER_READY="python3 '$HERE/drive_slice2d.py' \"\$OUT\" real" \
      "$HERE/run-headless.sh" "$OUT/real" --theme dark > "$OUT/real.log" 2>&1; then
    echo "real: $(tail -n 1 "$OUT/real.log")"
  else
    echo "real: FAILED ($(grep -E 'checks passed$' "$OUT/real.log" | tail -n 1))"
    STATUS=1
  fi
  grep -E '^FAIL ' "$OUT/real.log"
fi

if has perf; then
  if "$HERE/run-headless.sh" "$OUT/perf" --fidelity-fixture changes-20000-lines --theme dark --fidelity-measure "${MEASURE_SECONDS:-6}" > "$OUT/perf.log" 2>&1 \
      && [ -s "$OUT/perf/perf.json" ]; then
    echo "perf (V2d-16, printed, not asserted):"
    cat "$OUT/perf/perf.json"
    echo
  else
    echo "perf: no measurement was written (see $OUT/perf/app.log)"
    STATUS=1
  fi
fi

if has captures; then
  mkdir -p "$OUT/captures/run"
  for FIXTURE in ${FIXTURES:-thread-with-changes changes-scratchpad changes-nothing-yet changes-no-changes changes-not-recorded changes-binary changes-cut changes-notes changes-20000-lines}; do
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
  # The panel at the minimum window (section 10.5), where it is 300 wide.
  for THEME in ${THEMES:-dark light flexoki-dark}; do
    RUN="$OUT/captures/run/minimum.$THEME"
    if SCREEN_W=1920 SCREEN_H=1280 GDK_SCALE=2 "$HERE/run-headless.sh" "$RUN" --fidelity-fixture thread-with-changes --theme "$THEME" > "$RUN.log" 2>&1; then
      cp "$RUN/screen.png" "$OUT/captures/thread-with-changes.minimum.$THEME.png"
    else
      echo "captures: the minimum window in $THEME did not produce a capture (see $RUN/app.log)"
      STATUS=1
    fi
  done
  # The states no fixture opens on, reached from the keyboard, then captured.
  for STATE in whole-thread second-file focus; do
    for THEME in ${THEMES:-dark light flexoki-dark}; do
      RUN="$OUT/captures/run/$STATE.$THEME"
      if GTK_A11Y=atspi WM=kwin_x11 SCREEN_W=2880 SCREEN_H=1800 GDK_SCALE=2 \
          AFTER_READY="python3 '$HERE/drive_slice2d.py' \"\$OUT\" open-$STATE" \
          "$HERE/run-headless.sh" "$RUN" --fidelity-fixture thread-with-changes --theme "$THEME" > "$RUN.log" 2>&1; then
        cp "$RUN/screen.png" "$OUT/captures/thread-with-changes.$STATE.$THEME.png"
      else
        echo "captures: $STATE $THEME did not produce a capture (see $RUN.log)"
        STATUS=1
      fi
    done
  done
  echo "captures: $(find "$OUT/captures" -maxdepth 1 -name '*.png' | wc -l) images in $OUT/captures"
fi
exit "$STATUS"
