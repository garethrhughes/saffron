#!/usr/bin/env bash
# Fidelity layers 1 and 2 (ADR 0015) for what slice 1 builds: launches the Linux head under Xvfb on the
# in-memory fakes for each of the WsNew, Main and Providers frames in each of the three themes, then compares
#   - its element boxes with docs/design/reference/<Frame>.geometry.json (tests/fidelity/<Frame>.slice1.json
#     lists the elements; tolerance 1 px on any edge, ADR 0015 as amended 2026-11-30), and
#   - the colour of the capture at the points the app names with the generated role's colour (exact).
# Prints one line per run and the table of every miss; exits non-zero on any miss.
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

WIDTH=$((1440 * SCALE))
HEIGHT=$((900 * SCALE))
STATUS=0
for FRAME in ${FRAMES:-WsNew Main Providers}; do
  for THEME in ${THEMES:-dark light flexoki-dark}; do
    RUN="$OUT/$FRAME.$THEME"
    if ! SAFFRON_APP="$REPO/src/Saffron.App.Linux/bin/$CONFIGURATION/net11.0/Saffron" SCREEN_W="$WIDTH" SCREEN_H="$HEIGHT" GDK_SCALE="$SCALE" \
        "$HERE/run-headless.sh" "$RUN" --fidelity-fixture "$FRAME" --theme "$THEME"; then
      echo "$FRAME $THEME: the app did not produce a dump (see $RUN/app.log)"
      STATUS=1
      continue
    fi

    if "$DOTNET" "$COMPARE" "$REPO/docs/design/reference/$FRAME.geometry.json" "$RUN/geometry.json" "$REPO/tests/fidelity/$FRAME.slice1.json" > "$RUN/geometry.md"; then
      echo "$FRAME $THEME geometry: $(tail -n 1 "$RUN/geometry.md")"
    else
      echo "$FRAME $THEME geometry: $(tail -n 1 "$RUN/geometry.md")"
      grep -E '\| (FAIL|MISSING) \|$|^error' "$RUN/geometry.md"
      STATUS=1
    fi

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
