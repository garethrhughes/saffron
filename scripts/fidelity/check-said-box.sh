#!/usr/bin/env bash
# What a blocked agent said, in the real window (feature 0047, DQ-479; infosec H-S16 to H-S18): that Saffron's sentence and every button are in view with its box, as high as the
# window and the thread's own view let it be, also with the terminal drawer open under it (drive_said_box.py). In the isolated session run-headless.sh starts.
#
#   scripts/fidelity/check-said-box.sh <empty out-dir> [Debug]
#
# SIZES narrows what runs; THEME is light, flexoki-dark or dark (dark when not given). Needs: kwin_x11, xclip, ffmpeg, python3 with numpy.
set -u

fail() { echo "check-said-box: $*" >&2; exit 1; }

[ $# -ge 1 ] || fail "usage: check-said-box.sh <empty out-dir> [Debug]"
HERE="$(dirname "$(readlink -f "$0")")"
REPO="$(readlink -f "$HERE/../..")"
mkdir -p "$1" || fail "cannot create $1"
OUT="$(readlink -f "$1")"
[ -z "$(ls -A "$OUT")" ] || fail "$OUT is not empty"
export SAFFRON_APP="$REPO/src/Saffron.App.Linux/bin/${2:-Debug}/net11.0/Saffron"
STATUS=0
for SIZE in ${SIZES:-960x640 1440x799 1440x800 1440x900}; do
  AT="$OUT/$SIZE"
  if ! PRIVATE_HOME=1 GTK_A11Y=atspi WM=kwin_x11 SCREEN_W="${SIZE%x*}" SCREEN_H="${SIZE#*x}" AFTER_READY="python3 '$HERE/drive_said_box.py' \"\$OUT\"" \
      "$HERE/run-headless.sh" "$AT" --fidelity-fixture rounds-blocked-long --theme "${THEME:-dark}" > "$AT.log" 2>&1; then
    STATUS=1
  fi
  echo "$SIZE: $(tail -n 1 "$AT.log")"
  grep -e '^FAIL ' -e '^     ' "$AT.log"
done
exit "$STATUS"
