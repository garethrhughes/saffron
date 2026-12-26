#!/bin/bash
# Runs the spike's window under Xvfb on a private bus with a HOME of its own, and a driver beside it.
#   tools/run.sh <new-out-dir> <direct|canvas|vte> <driver command...>
# SPIKE_VTE names the unpacked libvte-2.91-gtk4.so.0. Whatever is left in the run's own session is stopped at the end.
set -u
HERE="$(dirname "$(readlink -f "$0")")"
if [ "${INNER:-}" != 1 ]; then
  mkdir -p "$1/home" "$1/rt" || exit 1; OUT="$(readlink -f "$1")"; shift
  chmod 700 "$OUT/rt"; rm -f "$OUT/ready" "$OUT/reply" "$OUT/ctl"; mkfifo "$OUT/ctl"
  INNER=1 setsid --wait env -i PATH="$PATH" DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}" HOME="$OUT/home" XDG_RUNTIME_DIR="$OUT/rt" LANG=C.UTF-8 INNER=1 \
    GDK_BACKEND=x11 GSK_RENDERER="${GSK_RENDERER:-cairo}" GTK_A11Y="${GTK_A11Y:-none}" GDK_DEBUG=no-portals GTK_IM_MODULE="${GTK_IM_MODULE:-simple}" NO_AT_BRIDGE=1 \
    SPIKE_OUT="$OUT" SPIKE_VIEW="$1" SPIKE_SIZE="${SPIKE_SIZE:-}" SPIKE_LOCKED="${SPIKE_LOCKED:-1}" SPIKE_VTE_SCALE="${SPIKE_VTE_SCALE:-1.2}" SPIKE_CHILD="${SPIKE_CHILD:-/bin/bash|--norc|-i}" SPIKE_VTE="${SPIKE_VTE:-}" \
    xvfb-run -a -s "-screen 0 1440x900x24 -dpi 96 -nolisten tcp ${XVFB_EXTRA:--extension GLX}" \
    dbus-run-session --config-file="$HERE/../../../scripts/fidelity/private-bus.conf" -- "$0" "$OUT" "$@" 2> "$OUT/session.log" < /dev/null
  STATUS=$?
  SID="$(cat "$OUT/sid" 2>/dev/null)"
  case "$SID" in ''|*[!0-9]*) ;; *) [ "$SID" != "$(ps -o sid= -p $$ | tr -d ' ')" ] && for p in $(pgrep -s "$SID"); do kill "$p" 2>/dev/null; done ;; esac
  exit $STATUS
fi
OUT="$1"; shift 2
ps -o sid= -p $$ | tr -d ' ' > "$OUT/sid"
"$HERE/../Spike.Terminal/bin/Release/net11.0/Spike.Terminal" > "$OUT/app.log" 2>&1 &
APP=$!
for _ in $(seq 150); do [ -e "$OUT/ready" ] && break; kill -0 $APP 2>/dev/null || break; sleep 0.1; done
[ -e "$OUT/ready" ] || { echo "not ready"; tail -20 "$OUT/app.log"; kill $APP 2>/dev/null; exit 1; }
"$@"; STATUS=$?
kill $APP 2>/dev/null; wait $APP 2>/dev/null
exit $STATUS
