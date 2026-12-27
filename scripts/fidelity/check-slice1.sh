#!/usr/bin/env bash
# Slice 1's evidence that needs more than element boxes (feature brief 0001, section 7.4, workstream B).
# Everything runs in the isolated session run-headless.sh starts: Xvfb, a private bus, no Wayland display.
# Synthetic input goes to that X display only; nothing is shown on, or sent to, the desktop it is run from.
#
#   scripts/fidelity/check-slice1.sh <empty out-dir> [Debug|Release]
#
# Writes under <out-dir>:
#   drive/        input and AT-SPI: roles and names, Tab order, composer keys, token entry, start, pause,
#                 follow-up, delete, button states, drag, maximise, close        (drive.json, captures)
#   minimise/     the Minimise button
#   tables/       a reply's wide and long tables: the wheel over the bar, the order cells are read in (feature 0041)
#   links-minimum/ that dialog at its fullest in the smallest window
#   links-streaming/ a link's dialog left open while the reply streams on and the link's row goes far (feature 0041)
#   links-long/   an address longer than its area, each line of it looked for in the pixels (feature 0047); links-long-minimum/ in the smallest window
#   file-view/    a file longer than its view, in the same way; file-view-minimum/ in the smallest window
#   links/        a reply's links: the pointer, the keyboard, the dialog, and that nothing is opened without it (feature 0041)
#   perf/         frame time while the 5,000-item fixture streams at 100 tokens a second  (perf.json)
#   perf-reply/   the same while a reply of 20 tables and 200 links streams at 400 tokens a second (feature 0041, AC-17)
#   captures/     every screen and scripted state in every theme at 2x            (<fixture>.<theme>.png)
# Needs: kwin_x11, at-spi2-core, python3 with gi (Atspi) and Pillow, xwininfo, ffmpeg.
# Environment: PARTS narrows what runs (space-separated: drive minimise tables links reading perf captures).
set -u

fail() { echo "check-slice1: $*" >&2; exit 1; }

[ $# -ge 1 ] || fail "usage: check-slice1.sh <empty out-dir> [Debug|Release]"
HERE="$(dirname "$(readlink -f "$0")")"
REPO="$(readlink -f "$HERE/../..")"
mkdir -p "$1" || fail "cannot create $1"
OUT="$(readlink -f "$1")"
CONFIGURATION="${2:-Debug}"
[ -z "$(ls -A "$OUT")" ] || fail "$OUT is not empty"
export SAFFRON_APP="$REPO/src/Saffron.App.Linux/bin/$CONFIGURATION/net11.0/Saffron"
PARTS="${PARTS:-drive minimise tables links reading perf captures}"
PERF_SECONDS="${PERF_SECONDS:-10}"
FRAME_BUDGET_MS="16.7"
STATUS=0

has() { case " $PARTS " in *" $1 "*) return 0 ;; *) return 1 ;; esac; }

if has drive || has minimise || has tables || has links || has reading; then
  for tool in kwin_x11 xwininfo python3; do
    command -v "$tool" > /dev/null || fail "$tool is not installed"
  done
fi

drive() {
  GTK_A11Y=atspi WM=kwin_x11 SCREEN_W="${4:-1700}" SCREEN_H="${5:-1100}" \
    AFTER_READY="python3 '$HERE/drive_slice1.py' \"\$OUT\" $1" \
    "$HERE/run-headless.sh" "$OUT/$2" --fidelity-fixture "${3:-first-run}" --theme dark > "$OUT/$2.log" 2>&1
}

if has drive; then
  if drive main drive; then echo "drive: $(tail -n 1 "$OUT/drive.log")"; else echo "drive: FAILED"; grep '^FAIL' "$OUT/drive.log"; STATUS=1; fi
fi

if has minimise; then
  if drive minimise minimise; then echo "minimise: $(tail -n 1 "$OUT/minimise.log")"; else echo "minimise: FAILED"; grep '^FAIL' "$OUT/minimise.log"; STATUS=1; fi
fi

if has tables; then
  if drive tables tables reply-tables; then echo "tables: $(tail -n 1 "$OUT/tables.log")"; else echo "tables: FAILED"; grep '^FAIL' "$OUT/tables.log"; STATUS=1; fi
fi

if has links; then
  if drive links-minimum links-minimum reply-links 960 640; then echo "links-minimum: $(tail -n 1 "$OUT/links-minimum.log")"; else echo "links-minimum: FAILED"; grep '^FAIL' "$OUT/links-minimum.log"; STATUS=1; fi
  if drive links-streaming links-streaming reply-slow; then echo "links-streaming: $(tail -n 1 "$OUT/links-streaming.log")"; else echo "links-streaming: FAILED"; grep '^FAIL' "$OUT/links-streaming.log"; STATUS=1; fi
  if drive links links reply-links; then echo "links: $(tail -n 1 "$OUT/links.log")"; else echo "links: FAILED"; grep '^FAIL' "$OUT/links.log"; STATUS=1; fi
fi

if has reading; then
  for READ in "links-long reply-links" "file-view file-view"; do
    read -r SCENARIO FIXTURE <<< "$READ"
    for SIZE in "1440 900" "960 640"; do
      FOLDER="$SCENARIO"
      if [ "$SIZE" = "960 640" ]; then FOLDER="$SCENARIO-minimum"; fi
      # shellcheck disable=SC2086  # SIZE is two words
      if drive "$SCENARIO" "$FOLDER" "$FIXTURE" $SIZE; then echo "$FOLDER: $(tail -n 1 "$OUT/$FOLDER.log")"; else echo "$FOLDER: FAILED"; grep '^FAIL' "$OUT/$FOLDER.log"; STATUS=1; fi
    done
  done
fi

perf() { # fixture, folder
  if "$HERE/run-headless.sh" "$OUT/$2" --fidelity-fixture "$1" --theme dark --fidelity-measure "$PERF_SECONDS" > "$OUT/$2.log" 2>&1; then
    # Xvfb renders in software (GSK_RENDERER=cairo): these are not the numbers of a real window.
    python3 - "$OUT/$2/perf.json" "$FRAME_BUDGET_MS" "$2" <<'PY' || STATUS=1
import json, sys
perf = json.load(open(sys.argv[1]))
budget = float(sys.argv[2])
# AC-24: a closed row is measured once and never again. A streamed block that is still open is the tail; every
# other measure must be a row's first: one as each streamed block closes, plus any row loaded with the thread
# that had not been in range before.
# The last added row may still be the open one, and only then is one fewer measured.
added = perf["rowsAtEnd"] - perf["rowsAtStart"]
frozen = perf["closedRowRemeasures"] == 0 and perf["otherRowMeasures"] == perf["closingMeasures"] and perf["closingMeasures"] >= added - (1 if perf["lastRowIsOpen"] else 0) and perf["tailRowMeasures"] > 0
ok = perf["frameMsP95"] <= budget and perf["atBottom"] and perf["frames"] > 0 and frozen
print(f"{sys.argv[3]}: {perf['frames']} frames in {perf['seconds']:g} s at {perf['tokensPerSecond']:g} tokens/s over {perf['rowsAtStart']} rows; "
      f"p50 {perf['frameMsP50']} ms, p95 {perf['frameMsP95']} ms, max {perf['frameMsMax']} ms, {perf['framesOverBudget']} over {budget} ms; "
      f"tail row measured {perf['tailRowMeasures']} times; {perf['closingMeasures']} first measures of closed rows ({added} rows added); "
      f"closed rows measured again: {perf['closedRowRemeasures']}; "
      f"{perf['rowViewsCreated']} row views; at bottom: {perf['atBottom']}  {'ok' if ok else 'FAIL'}")
sys.exit(0 if ok else 1)
PY
  else
    echo "$2: the app did not produce a dump (see $OUT/$2/app.log)"
    STATUS=1
  fi
}

if has perf; then
  perf long-thread perf
  perf reply-long perf-reply
fi

if has captures; then
  mkdir -p "$OUT/captures/run"
  FIXTURES="${FIXTURES:-WsNew Main Providers first-run first-run@providers keychain-unavailable keychain-unavailable@providers keychain-locked@providers token-rejected token-rejected@providers runtime-missing@providers usage-limit streaming long-thread migration-failed database-newer}"
  for FIXTURE in $FIXTURES; do
    for THEME in ${THEMES:-dark light flexoki-dark}; do
      RUN="$OUT/captures/run/$FIXTURE.$THEME"
      MEASURE=""
      case "$FIXTURE" in streaming|long-thread) MEASURE="--fidelity-measure 2" ;; esac
      # shellcheck disable=SC2086  # MEASURE is two words or none
      if SCREEN_W=2880 SCREEN_H=1800 GDK_SCALE=2 "$HERE/run-headless.sh" "$RUN" --fidelity-fixture "$FIXTURE" --theme "$THEME" $MEASURE > "$RUN.log" 2>&1; then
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
