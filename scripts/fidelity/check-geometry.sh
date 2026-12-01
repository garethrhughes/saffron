#!/usr/bin/env bash
# Fidelity layers 1 and 2 (ADR 0015) for what slices 1 to 2c build: launches the Linux head under Xvfb on the
# in-memory fakes for each of the WsNew, Main, Providers, WsFailed and WsApproval frames in each of the three themes,
# then compares
#   - its element boxes with docs/design/reference/<Frame>.geometry.json (tests/fidelity/<Frame>.slice1.json for
#     Providers; for WsNew tests/fidelity/WsNew.slice2c.json on the new-thread-project fixture, with the project,
#     New worktree and main chips; for Main tests/fidelity/Main.slice2c.json on the thread-in-worktree fixture, with
#     Open folder; for WsFailed tests/fidelity/WsFailed.slice2a.json on the failed-after-tools fixture; for WsApproval
#     tests/fidelity/WsApproval.slice2b.json on the waiting-approval fixture, lists the elements;
#     tolerance 1 px on any edge, ADR 0015 as amended 2026-11-30), and
#   - the colour of the capture at the points the app names with the generated role's colour (exact).
# Prints one line per run and the table row of every miss; exits non-zero on any miss, except a box listed in
# tests/fidelity/known-design-defects.tsv, which is reported by name as a known design defect.
#
#   scripts/fidelity/check-geometry.sh <empty out-dir> [Debug|Release]
#
# Environment: FRAMES and THEMES narrow the runs (space-separated); SCALE=2 runs at 2x (2880x1800).
# Build first: dotnet build Saffron.slnx (a Release build needs -p:SaffronFidelityHooks=true).
set -u

fail() { echo "check-geometry: $*" >&2; exit 1; }

[ $# -ge 1 ] || fail "usage: check-geometry.sh <empty out-dir> [Debug|Release]"
HERE="$(dirname "$(readlink -f "$0")")"
REPO="$(readlink -f "$HERE/../..")"
OUT="$1"
CONFIGURATION="${2:-Debug}"
SCALE="${SCALE:-1}"
DOTNET="${DOTNET_ROOT:-$HOME/.dotnet}/dotnet"
[ -x "$DOTNET" ] || DOTNET="$(command -v dotnet)" || fail "dotnet is not installed"
COMPARE="$REPO/tools/Saffron.Fidelity.Compare/bin/$CONFIGURATION/net11.0/Saffron.Fidelity.Compare.dll"
[ -f "$COMPARE" ] || fail "$COMPARE is not built"
command -v ffmpeg > /dev/null || fail "ffmpeg is not installed"
mkdir -p "$OUT" || fail "cannot create $OUT"
[ -z "$(ls -A "$OUT")" ] || fail "$OUT is not empty"

# Frame and element id of each known design defect, tab-separated.
grep -v -E '^(#|$)' "$REPO/tests/fidelity/known-design-defects.tsv" | cut -f 1,2 > "$OUT/known.tsv"

WIDTH=$((1440 * SCALE))
HEIGHT=$((900 * SCALE))
STATUS=0
# The fixture each frame is drawn from, and the file that lists what is compared.
fixture_of() {
  case "$1" in
    WsNew) echo "new-thread-project" ;;
    Main) echo "thread-in-worktree" ;;
    WsFailed) echo "failed-after-tools" ;;
    WsApproval) echo "waiting-approval" ;;
    *) echo "$1" ;;
  esac
  return 0
}
expectations_of() {
  case "$1" in
    WsFailed) echo "$REPO/tests/fidelity/WsFailed.slice2a.json" ;;
    WsApproval) echo "$REPO/tests/fidelity/WsApproval.slice2b.json" ;;
    WsNew|Main) echo "$REPO/tests/fidelity/$1.slice2c.json" ;;
    *) echo "$REPO/tests/fidelity/$1.slice1.json" ;;
  esac
  return 0
}

for FRAME in ${FRAMES:-WsNew Main Providers WsFailed WsApproval}; do
  FIXTURE="$(fixture_of "$FRAME")"
  EXPECTATIONS="$(expectations_of "$FRAME")"
  for THEME in ${THEMES:-dark light flexoki-dark}; do
    RUN="$OUT/$FRAME.$THEME"
    if ! SAFFRON_APP="$REPO/src/Saffron.App.Linux/bin/$CONFIGURATION/net11.0/Saffron" SCREEN_W="$WIDTH" SCREEN_H="$HEIGHT" GDK_SCALE="$SCALE" \
        "$HERE/run-headless.sh" "$RUN" --fidelity-fixture "$FIXTURE" --theme "$THEME"; then
      echo "$FRAME $THEME: the app did not produce a dump (see $RUN/app.log)"
      STATUS=1
      continue
    fi

    "$DOTNET" "$COMPARE" "$REPO/docs/design/reference/$FRAME.geometry.json" "$RUN/geometry.json" "$EXPECTATIONS" > "$RUN/geometry.md"
    COMPARED=$?
    echo "$FRAME $THEME geometry: $(tail -n 1 "$RUN/geometry.md")"
    if [ "$COMPARED" -gt 1 ]; then
      grep -E '^error' "$RUN/geometry.md"
      STATUS=1
    fi

    # Every miss is printed. One listed in known-design-defects.tsv for this frame is named as such and does
    # not fail the run; any other does. A listed box that now passes fails the run too, so the list cannot rot.
    while IFS= read -r LINE; do
      ID="$(printf '%s' "$LINE" | sed -E 's/^\| ([^|]*[^| ]) +\|.*/\1/')"
      if grep -q -F -x "$FRAME	$ID" "$OUT/known.tsv"; then
        echo "  KNOWN DESIGN DEFECT (recorded for the designer, not a build failure): $LINE"
      else
        echo "  $LINE"
        STATUS=1
      fi
    done < <(grep -E '\| (FAIL|MISSING) \|$' "$RUN/geometry.md")
    while IFS= read -r KNOWN; do
      ID="${KNOWN#*	}"
      if [ "${KNOWN%%	*}" = "$FRAME" ] && grep -q -F "| $ID |" "$RUN/geometry.md" && ! grep -F "| $ID |" "$RUN/geometry.md" | grep -q -E '\| (FAIL|MISSING) \|$'; then
        echo "  $ID is listed in tests/fidelity/known-design-defects.tsv but is now within tolerance: remove its line"
        STATUS=1
      fi
    done < "$OUT/known.tsv"

    if ! ffmpeg -loglevel error -y -i "$RUN/screen.png" -f rawvideo -pix_fmt rgb24 "$RUN/screen.rgb"; then
      echo "$FRAME $THEME colours: the capture could not be read"
      STATUS=1
      continue
    fi

    if "$DOTNET" "$COMPARE" colours "$RUN/colours.json" "$RUN/screen.rgb" "$WIDTH" "$HEIGHT" "$SCALE" > "$RUN/colours.md"; then
      echo "$FRAME $THEME colours: $(tail -n 1 "$RUN/colours.md")"
    else
      echo "$FRAME $THEME colours: $(tail -n 1 "$RUN/colours.md")"
      grep -E '\| FAIL \|$|^error' "$RUN/colours.md"
      STATUS=1
    fi
    rm -f "$RUN/screen.rgb"
  done
done
exit "$STATUS"
