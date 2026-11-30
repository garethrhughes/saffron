#!/usr/bin/env bash
# Fidelity layer 1 (ADR 0015) for what is built so far: launches the Linux head under Xvfb with the Main
# frame's example content, then compares its element boxes with docs/design/reference/Main.geometry.json.
# Tolerance: 1 px on any edge, position and size (ADR 0015, amended 2026-11-30). Exits non-zero on any miss.
#
#   scripts/fidelity/check-geometry.sh <empty out-dir> [Debug|Release]
#
# Build first: dotnet build Saffron.slnx (a Release build needs -p:SaffronFidelityHooks=true).
set -u

fail() { echo "check-geometry: $*" >&2; exit 1; }

[ $# -ge 1 ] || fail "usage: check-geometry.sh <empty out-dir> [Debug|Release]"
HERE="$(dirname "$(readlink -f "$0")")"
REPO="$(readlink -f "$HERE/../..")"
OUT="$1"
CONFIGURATION="${2:-Debug}"
DOTNET="${DOTNET_ROOT:-$HOME/.dotnet}/dotnet"
[ -x "$DOTNET" ] || DOTNET="$(command -v dotnet)" || fail "dotnet is not installed"
COMPARE="$REPO/tools/Saffron.Fidelity.Compare/bin/$CONFIGURATION/net11.0/Saffron.Fidelity.Compare.dll"
[ -f "$COMPARE" ] || fail "$COMPARE is not built"

SAFFRON_APP="$REPO/src/Saffron.App.Linux/bin/$CONFIGURATION/net11.0/Saffron" \
  "$HERE/run-headless.sh" "$OUT" --fidelity-fixture Main --theme dark || fail "the app did not produce a dump"

"$DOTNET" "$COMPARE" "$REPO/docs/design/reference/Main.geometry.json" "$OUT/geometry.json" "$REPO/tests/fidelity/Main.slice0.json"
