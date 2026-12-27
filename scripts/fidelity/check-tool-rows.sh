#!/usr/bin/env bash
# Consecutive tool calls are one box (docs/design/DELTA-2026-12-27-tool-rows.md, "To check"), looked at in the pixels: the tool-rows fixture's steps, each
# with a picture, at 1440x900 and 960x640, in the three themes, at 100, 125 and 150%. A nested, virtual KWin draws them, because X has no scale between two
# whole ones. Nothing is shown on, or sent to, the desktop it is run from.
#
#   scripts/fidelity/check-tool-rows.sh <empty out-dir> [Debug]
#
# SIZES, THEMES and SCALES narrow what runs; RENDERER is GTK's (cairo when not given). Writes <out-dir>/<size>.<theme>.<scale>/NN-step.png, and what
# drive_tool_rows.py found in them on the output. Needs: kwin_wayland, kscreen-doctor, dbus-run-session, python3 with gi, numpy and PIL.
set -u

fail() { echo "check-tool-rows: $*" >&2; exit 1; }

[ $# -ge 1 ] || fail "usage: check-tool-rows.sh <empty out-dir> [Debug]"
HERE="$(dirname "$(readlink -f "$0")")"
REPO="$(readlink -f "$HERE/../..")"

if [ "${SAFFRON_TOOL_ROWS_INNER:-}" != 1 ]; then
  for TOOL in kwin_wayland kscreen-doctor dbus-run-session python3; do
    command -v "$TOOL" > /dev/null || fail "$TOOL is not installed"
  done
  mkdir -p "$1" || fail "cannot create $1"
  OUT="$(readlink -f "$1")"
  [ -z "$(ls -A "$OUT")" ] || fail "$OUT is not empty"
  export SAFFRON_APP="${SAFFRON_APP:-$REPO/src/Saffron.App.Linux/bin/${2:-Debug}/net11.0/Saffron}"
  [ -x "$SAFFRON_APP" ] || fail "$SAFFRON_APP is not built"
  STATUS=0
  for SIZE in ${SIZES:-1440x900 960x640}; do
    for THEME in ${THEMES:-dark light flexoki-dark}; do
      for SCALE in ${SCALES:-1 1.25 1.5}; do
        RUN="$OUT/$SIZE.$THEME.$SCALE"
        mkdir -p "$RUN/home/.config"
        # Not in <out-dir>: a socket's whole path has 107 characters at most.
        RUNTIME="$(mktemp -d "${XDG_RUNTIME_DIR:-/tmp}/saffron-rows-XXXXXX")" || fail "cannot create a runtime folder"
        # A home, a data folder and a session of the run's own, with no display of the desktop's in it.
        env -u DISPLAY -u WAYLAND_DISPLAY SAFFRON_TOOL_ROWS_INNER=1 HOME="$RUN/home" XDG_CONFIG_HOME="$RUN/home/.config" XDG_CACHE_HOME="$RUN/home/.cache" \
          XDG_DATA_HOME="$RUN/data" XDG_RUNTIME_DIR="$RUNTIME" DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}" SIZE="$SIZE" THEME="$THEME" SCALE="$SCALE" \
          setsid --wait dbus-run-session --config-file="$HERE/private-bus.conf" -- "$0" "$RUN" > "$RUN/check.log" 2> "$RUN/session.log" < /dev/null
        RESULT=$?
        SID="$(tr -d ' ' < "$RUN/session.sid" 2> /dev/null)"
        case "$SID" in ''|*[!0-9]*) ;; *) for PID in $(pgrep -s "$SID"); do kill "$PID" 2> /dev/null; done ;; esac
        rm -rf --one-file-system "$RUNTIME" 2> /dev/null
        echo "$SIZE $THEME $SCALE: $(tail -n 1 "$RUN/check.log")"
        grep '^FAIL ' "$RUN/check.log"
        [ "$RESULT" -eq 0 ] || STATUS=1
      done
    done
  done
  exit "$STATUS"
fi

OUT="$1"
ps -o sid= -p $$ > "$OUT/session.sid"

# The app's window fills the screen from the start: KWin forces it.
cat > "$XDG_CONFIG_HOME/kwinrulesrc" << 'RULES'
[General]
count=1
rules=1

[1]
Description=fill
maximizehoriz=true
maximizehorizrule=2
maximizevert=true
maximizevertrule=2
types=1
RULES

read -r WIDTH HEIGHT < <(python3 -c "import sys; w, h, s = sys.argv[1:]; print(round(int(w) * float(s)), round(int(h) * float(s)))" "${SIZE%x*}" "${SIZE#*x}" "$SCALE")
KWIN_SCREENSHOT_NO_PERMISSION_CHECKS=1 kwin_wayland --virtual --width "$WIDTH" --height "$HEIGHT" \
  --socket saffron-tool-rows --no-lockscreen --no-global-shortcuts > "$OUT/kwin.log" 2>&1 &
KWIN_PID=$!
APP_PID=""
stop() {
  if [ -n "$APP_PID" ]; then kill "$APP_PID" 2> /dev/null; wait "$APP_PID" 2> /dev/null; fi
  kill "$KWIN_PID" 2> /dev/null
  wait "$KWIN_PID" 2> /dev/null
}
trap stop EXIT
for _ in $(seq 100); do
  [ -S "$XDG_RUNTIME_DIR/saffron-tool-rows" ] && break
  sleep 0.1
done
[ -S "$XDG_RUNTIME_DIR/saffron-tool-rows" ] || fail "kwin_wayland did not start (see $OUT/kwin.log)"

# Its --scale makes the screen larger and leaves its windows at 100%.
WAYLAND_DISPLAY=saffron-tool-rows QT_QPA_PLATFORM=wayland KSCREEN_BACKEND_INPROCESS=1 kscreen-doctor "output.1.scale.$SCALE" > "$OUT/scale.log" 2>&1

WAYLAND_DISPLAY=saffron-tool-rows GDK_BACKEND=wayland GSK_RENDERER="${RENDERER:-cairo}" GTK_A11Y=none GDK_DEBUG=no-portals \
  "$SAFFRON_APP" --fidelity-out "$OUT" --fidelity-fixture tool-rows --theme "$THEME" > "$OUT/app.log" 2>&1 &
APP_PID=$!
python3 "$HERE/drive_tool_rows.py" "$OUT" "$SIZE" "$SCALE" "$APP_PID"
