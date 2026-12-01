#!/usr/bin/env bash
# Checks the app's own window frame where transparency is real: a nested, headless KWin (Wayland, virtual
# output) on a private D-Bus session, with a magenta window behind the app. For each theme it captures the
# window normal, maximised and tiled left, and checks the corners: rounded into transparency when normal
# (no theme background showing through), square with no seam when maximised or tiled.
#
#   scripts/fidelity/window-frame/check.sh <empty out-dir> [theme ...]      (default: dark light flexoki-dark)
#
# A local check, not a CI job: it needs kwin_wayland, qdbus6 and python3 with gi (GTK 4), Pillow and numpy.
# Nothing is shown on the desktop it is run from, and no input is sent anywhere. Plain Xvfb cannot do this:
# without a compositor there is no transparency to see.
# The script deletes nothing. The nested KWin removes its own socket when it stops, and anything the run
# started that is still alive afterwards is stopped by its session id.
set -u

fail() { echo "window-frame: $*" >&2; exit 1; }

[ $# -ge 1 ] || fail "usage: check.sh <empty out-dir> [theme ...]"
HERE="$(dirname "$(readlink -f "$0")")"
REPO="$(readlink -f "$HERE/../../..")"
mkdir -p "$1" || fail "cannot create $1"
OUT="$(readlink -f "$1")"
shift

# Everything the run started lives in one session of its own (setsid). Whatever is still in it afterwards
# (a service the private bus activated outlives the bus) is this run's and nobody else's, and is stopped by
# that session id.
stop_leftovers() {
  local sid pid
  sid="$(tr -d ' ' < "$OUT/session.sid" 2> /dev/null)"
  case "$sid" in ''|*[!0-9]*) return 0 ;; esac
  if [ "$sid" = "$(ps -o sid= -p $$ | tr -d ' ')" ]; then return 0; fi
  for pid in $(pgrep -s "$sid"); do
    kill "$pid" 2> /dev/null
  done
  return 0
}

if [ "${SAFFRON_FRAME_INNER:-}" != "1" ]; then
  for tool in dbus-run-session kwin_wayland qdbus6 python3; do
    command -v "$tool" > /dev/null || fail "$tool is not installed"
  done
  [ -n "${XDG_RUNTIME_DIR:-}" ] || fail "XDG_RUNTIME_DIR is not set"
  if [ -e "$OUT/check.log" ]; then fail "$OUT already holds a run; give an empty directory"; fi
  # The private session's own services (portals, input methods) would otherwise hold this terminal open.
  # No display of the real desktop reaches the private session: a service its bus activates (a desktop
  # portal) would otherwise attach to the real desktop and be left running after the check.
  SAFFRON_FRAME_INNER=1 setsid --wait env -u DISPLAY -u WAYLAND_DISPLAY dbus-run-session -- "$0" "$OUT" "$@" > "$OUT/check.log" 2> "$OUT/session.log" < /dev/null
  STATUS=$?
  stop_leftovers
  cat "$OUT/check.log"
  exit "$STATUS"
fi

ps -o sid= -p $$ > "$OUT/session.sid"
APP="${SAFFRON_APP:-$REPO/src/Saffron.App.Linux/bin/Debug/net11.0/Saffron}"
[ -x "$APP" ] || fail "$APP is not built"
THEMES=("$@")
[ ${#THEMES[@]} -gt 0 ] || THEMES=(dark light flexoki-dark)

SCREEN_W=1800
SCREEN_H=1100
SOCKET="saffron-frame-$$"
KWIN_SCREENSHOT_NO_PERMISSION_CHECKS=1 kwin_wayland --virtual --width "$SCREEN_W" --height "$SCREEN_H" \
  --socket "$SOCKET" --no-lockscreen --no-global-shortcuts > "$OUT/kwin.log" 2>&1 &
KWIN_PID=$!
stop_kwin() {
  kill "$KWIN_PID" 2> /dev/null
  wait "$KWIN_PID" 2> /dev/null
}
trap stop_kwin EXIT
for _ in $(seq 1 100); do
  if [ -S "$XDG_RUNTIME_DIR/$SOCKET" ]; then break; fi
  sleep 0.1
done
[ -S "$XDG_RUNTIME_DIR/$SOCKET" ] || fail "kwin_wayland did not start (see $OUT/kwin.log)"

export WAYLAND_DISPLAY="$SOCKET" GDK_BACKEND=wayland GSK_RENDERER="${GSK_RENDERER:-cairo}" GTK_A11Y=none
export GDK_DEBUG="${GDK_DEBUG:-no-portals}"
export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
unset DISPLAY

# Runs a snippet inside the nested KWin: the only way to change a window's state without sending input.
kwin_script() {
  local file="$OUT/$1.js" id
  printf 'const w = workspace.windowList().find(c => (c.caption === "Saffron" || c.caption.endsWith(" — Saffron")));\n%s\n' "$2" > "$file"
  id=$(qdbus6 org.kde.KWin /Scripting org.kde.kwin.Scripting.loadScript "$file" "saffron-$1-$RANDOM") || return 1
  qdbus6 org.kde.KWin "/Scripting/Script$id" org.kde.kwin.Script.run > /dev/null || return 1
  sleep 1.2
  qdbus6 org.kde.KWin "/Scripting/Script$id" org.kde.kwin.Script.stop > /dev/null
  return 0
}

STATUS=0
for THEME in "${THEMES[@]}"; do
  RUN="$OUT/$THEME"
  mkdir -p "$RUN"
  python3 "$HERE/frame_tools.py" backdrop 60 > "$RUN/backdrop.log" 2>&1 &
  BACKDROP_PID=$!
  sleep 1.5
  XDG_DATA_HOME="$RUN/data" "$APP" --fidelity-out "$RUN" --fidelity-fixture Main --theme "$THEME" > "$RUN/app.log" 2>&1 &
  APP_PID=$!
  for _ in $(seq 1 300); do
    if [ -e "$RUN/ready" ]; then break; fi
    if ! kill -0 "$APP_PID" 2> /dev/null; then break; fi
    sleep 0.1
  done
  echo "== $THEME"
  if [ -e "$RUN/ready" ]; then
    sleep 0.5
    X=$(( (SCREEN_W - 1440) / 2 ))
    Y=$(( (SCREEN_H - 900) / 2 ))
    echo " normal (1440x900 at $X,$Y): corners must be transparent"
    if ! { python3 "$HERE/frame_tools.py" shot "$RUN/normal.png" && python3 "$HERE/frame_tools.py" rounded "$RUN/normal.png" "$X" "$Y" 1440 900; }; then echo "  FAIL: this step did not complete or did not pass"; STATUS=1; fi
    echo " maximised: corners must be square"
    if ! { kwin_script max 'w.setMaximize(true, true);' && python3 "$HERE/frame_tools.py" shot "$RUN/maximised.png" \
      && python3 "$HERE/frame_tools.py" square "$RUN/maximised.png" 0 0 "$SCREEN_W" "$SCREEN_H"; }; then echo "  FAIL: this step did not complete or did not pass"; STATUS=1; fi
    echo " tiled left: corners must be square"
    if ! { kwin_script tile 'w.setMaximize(false, false); workspace.activeWindow = w; workspace.slotWindowQuickTileLeft();' \
      && python3 "$HERE/frame_tools.py" shot "$RUN/tiled.png" \
      && python3 "$HERE/frame_tools.py" square "$RUN/tiled.png" 0 0 $(( SCREEN_W / 2 )) "$SCREEN_H"; }; then echo "  FAIL: this step did not complete or did not pass"; STATUS=1; fi
  else
    echo " the app did not write $RUN/ready (see $RUN/app.log)"
    STATUS=1
  fi
  kill "$APP_PID" "$BACKDROP_PID" 2> /dev/null
  wait "$APP_PID" "$BACKDROP_PID" 2> /dev/null
done

if [ "$STATUS" -eq 0 ]; then echo "window frame: ok"; else echo "window frame: FAILED"; fi
exit "$STATUS"
