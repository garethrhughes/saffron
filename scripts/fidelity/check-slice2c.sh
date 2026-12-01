#!/usr/bin/env bash
# Slice 2c's UI evidence that needs more than element boxes (feature 0004, sections 9.1 to 9.5; AC-1, AC-2, AC-3,
# AC-6, AC-7). Everything runs in the isolated session run-headless.sh starts: Xvfb, a private bus, no Wayland display.
# Synthetic input goes to that X display only; nothing is shown on, or sent to, the desktop it is run from.
#
#   scripts/fidelity/check-slice2c.sh <empty out-dir> [Debug|Release]
#
# Writes under <out-dir>:
#   <scenario>/     AT-SPI roles and names and each step from the keyboard (drive.json): add-project, location, base,
#                   delete, missing, not-a-repo (scripts/fidelity/drive_slice2c.py says what each checks). Open folder
#                   runs on the fixture's fake chooser: the real GTK dialog needs a person (owner-run-2c.sh --dialog).
#   captures/       the slice 2c fixtures in every theme at 2x, for the review by eye against
#                   docs/design/reference/WsNew.*.png and Main.*.png; the chip lists, the delete prompt and the missing
#                   row have no frame                                              (<fixture>[.<state>].<theme>.png)
# The geometry of the chips, the side panel and Open folder is checked by check-geometry.sh (WsNew, Main). Needs:
# kwin_x11, at-spi2-core, python3 with gi (Atspi), xwininfo, ffmpeg. Environment: PARTS narrows what runs.
set -u

fail() { echo "check-slice2c: $*" >&2; exit 1; }

[ $# -ge 1 ] || fail "usage: check-slice2c.sh <empty out-dir> [Debug|Release]"
HERE="$(dirname "$(readlink -f "$0")")"
REPO="$(readlink -f "$HERE/../..")"
mkdir -p "$1" || fail "cannot create $1"
OUT="$(readlink -f "$1")"
CONFIGURATION="${2:-Debug}"
[ -z "$(ls -A "$OUT")" ] || fail "$OUT is not empty"
export SAFFRON_APP="$REPO/src/Saffron.App.Linux/bin/$CONFIGURATION/net11.0/Saffron"
PARTS="${PARTS:-add-project location base delete missing not-a-repo captures}"
STATUS=0

has() { case " $PARTS " in *" $1 "*) return 0 ;; *) return 1 ;; esac; }

fixture_of() {
  case "$1" in
    delete) echo "delete-worktree-thread" ;;
    missing) echo "project-missing" ;;
    not-a-repo) echo "new-thread-not-a-repo" ;;
    *) echo "new-thread-project" ;;
  esac
  return 0
}

drive() {
  GTK_A11Y=atspi WM=kwin_x11 SCREEN_W=1700 SCREEN_H=1100 \
    AFTER_READY="python3 '$HERE/drive_slice2c.py' \"\$OUT\" $1" \
    "$HERE/run-headless.sh" "$OUT/$1" --fidelity-fixture "$(fixture_of "$1")" --theme dark > "$OUT/$1.log" 2>&1
}

for SCENARIO in add-project location base delete missing not-a-repo; do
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
  for FIXTURE in ${FIXTURES:-new-thread-project new-thread-not-a-repo thread-in-worktree project-missing}; do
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
  # The states no fixture opens on: a chip's list and the delete prompt, opened from the keyboard, then captured.
  for STATE in location-list base-list project-list delete-prompt; do
    for THEME in ${THEMES:-dark light flexoki-dark}; do
      RUN="$OUT/captures/run/$STATE.$THEME"
      case "$STATE" in
        location-list|base-list|project-list) FIXTURE="new-thread-project" ;;
        *) FIXTURE="delete-worktree-thread" ;;
      esac
      if GTK_A11Y=atspi WM=kwin_x11 SCREEN_W=2880 SCREEN_H=1800 GDK_SCALE=2 \
          AFTER_READY="python3 '$HERE/drive_slice2c.py' \"\$OUT\" open-$STATE" \
          "$HERE/run-headless.sh" "$RUN" --fidelity-fixture "$FIXTURE" --theme "$THEME" > "$RUN.log" 2>&1; then
        cp "$RUN/screen.png" "$OUT/captures/$FIXTURE.$STATE.$THEME.png"
      else
        echo "captures: $STATE $THEME did not produce a capture (see $RUN.log)"
        STATUS=1
      fi
    done
  done
  echo "captures: $(find "$OUT/captures" -maxdepth 1 -name '*.png' | wc -l) images in $OUT/captures"
fi
exit "$STATUS"
