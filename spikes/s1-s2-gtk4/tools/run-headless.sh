#!/bin/bash
# Runs the spike head under Xvfb (X11 backend, Cairo software renderer) on a private D-Bus session,
# waits for the harness to write its dump, captures the screen, optionally runs a driver, then stops the app.
#   tools/run-headless.sh <out-dir> [driver command...]
# WM=kwin_x11 starts that window manager on the Xvfb display first.
# SPIKE_* variables are passed through to the app. SCREEN_W/SCREEN_H size the X screen (default 1440x900).
set -u
HERE="$(dirname "$(readlink -f "$0")")"
OUT="$(readlink -f "$1")"; shift
mkdir -p "$OUT"; rm -f "$OUT/ready"
export SPIKE_OUT="$OUT"
export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
export GDK_BACKEND=x11 GSK_RENDERER="${GSK_RENDERER:-cairo}" GTK_A11Y="${GTK_A11Y:-none}"
APP="$HERE/../Spike.Linux/bin/Release/net11.0/Spike.Linux"
if [ "${INNER:-}" != "1" ]; then
  INNER=1 exec dbus-run-session -- xvfb-run -a -s "-screen 0 ${SCREEN_W:-1440}x${SCREEN_H:-900}x24 -dpi 96 -nolisten tcp" "$0" "$OUT" "$@" 2> "$OUT/session.log"
fi
WMPID=""
if [ -n "${WM:-}" ]; then $WM > "$OUT/wm.log" 2>&1 & WMPID=$!; sleep 2; fi
"$APP" > "$OUT/app.log" 2>&1 &
PID=$!
for i in $(seq 1 600); do [ -e "$OUT/ready" ] && break; kill -0 $PID 2>/dev/null || break; sleep 0.1; done
if [ ! -e "$OUT/ready" ]; then echo "app did not become ready" >&2; kill $PID 2>/dev/null; exit 1; fi
xwd -root -silent -out "$OUT/screen.xwd" && ffmpeg -loglevel error -y -i "$OUT/screen.xwd" "$OUT/screen.png" && rm "$OUT/screen.xwd"
STATUS=0
if [ $# -gt 0 ]; then APP_PID=$PID "$@"; STATUS=$?; fi
kill $PID 2>/dev/null; wait $PID 2>/dev/null
[ -n "$WMPID" ] && kill $WMPID 2>/dev/null
exit $STATUS
