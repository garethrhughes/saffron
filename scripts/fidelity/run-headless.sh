#!/usr/bin/env bash
# Launches the Linux head under Xvfb with the fidelity hooks, waits for its element-box dump, captures the
# screen, and stops the app. Nothing is shown on, and no input is sent to, the desktop it is run from.
#
#   scripts/fidelity/run-headless.sh <out-dir> [app arguments...]
#
# Environment:
#   SAFFRON_APP       the built head (default: src/Saffron.App.Linux/bin/Debug/net11.0/Saffron)
#   SCREEN_W SCREEN_H the X screen size (default 1440x900, the design size)
#   WM                a window manager to start on the Xvfb display first (for example kwin_x11)
#   ROOT_COLOUR       a colour for the X root window, to see what is transparent (needs xsetroot)
#   GDK_SCALE         2 for a 2x capture (with SCREEN_W=2880 SCREEN_H=1800)
#   SAFFRON_DATA_HOME a data folder to use in place of <out-dir>/data, to launch again on the same data
#   PRIVATE_HOME      1 for a HOME, config, cache and runtime folder of the run's own under <out-dir>
#   KEYRING           1 (with PRIVATE_HOME=1) for a throwaway, unlocked, empty gnome-keyring on the private bus
#   NO_HOOKS          1 for a build without the fidelity hooks (Release): no dump is waited for
#   BEFORE_APP        a command started before the app and left running for the run; the app starts once it has printed a line
#   AFTER_READY       a command run once the window is up, before the capture (the input and AT-SPI driver)
#
# Writes into <out-dir>: geometry.json, ready, screen.png, app.log, session.log, and data/ (the app's own
# data folder for this run, so the real one is never touched).
set -u

fail() { echo "run-headless: $*" >&2; exit 1; }

[ $# -ge 1 ] || fail "usage: run-headless.sh <out-dir> [app arguments...]"
HERE="$(dirname "$(readlink -f "$0")")"
REPO="$(readlink -f "$HERE/../..")"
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

if [ "${SAFFRON_FIDELITY_INNER:-}" != "1" ]; then
  for tool in xvfb-run dbus-run-session xwd ffmpeg; do
    command -v "$tool" > /dev/null || fail "$tool is not installed"
  done
  # A stale result must never be read as this run's: the directory has to be free of one.
  if [ -e "$OUT/ready" ]; then fail "$OUT already holds a finished run; give an empty directory"; fi
  # Xvfb puts its socket here. A sandbox's own /tmp (Saffron's, which sets SAFFRON_SANDBOX=1) starts empty, so there the
  # folder is made as the host has it; on the host it is the system's to make.
  if [ "${SAFFRON_SANDBOX:-}" = "1" ] && [ ! -d /tmp/.X11-unix ]; then
    mkdir -m 1777 /tmp/.X11-unix || fail "cannot create /tmp/.X11-unix"
  fi
  # Xvfb first, then the private bus inside it, and no Wayland display at all: a service the bus activates
  # (a desktop portal, an input method) then sees only Xvfb and goes away with it. With the bus outside,
  # such a service inherits the real desktop's display, attaches to it and is left running after every run.
  # No GLX: the app draws with cairo, and with no GPU device (in a sandbox) Xvfb crashes loading a vendor's GL driver.
  # The bus has a config of its own (private-bus.conf): the session config with AppArmor mediation off, which a
  # read-only /sys (in a sandbox) makes fail at start. It is a throwaway bus for this run only.
  SAFFRON_FIDELITY_INNER=1 setsid --wait env -u WAYLAND_DISPLAY \
    xvfb-run -a -s "-screen 0 ${SCREEN_W:-1440}x${SCREEN_H:-900}x24 -dpi 96 -nolisten tcp -extension GLX" \
    dbus-run-session --config-file="$HERE/private-bus.conf" -- "$0" "$OUT" "$@" 2> "$OUT/session.log" < /dev/null
  STATUS=$?
  stop_leftovers
  exit "$STATUS"
fi

ps -o sid= -p $$ > "$OUT/session.sid"

APP="${SAFFRON_APP:-$REPO/src/Saffron.App.Linux/bin/Debug/net11.0/Saffron}"
[ -x "$APP" ] || fail "$APP is not built"

export GDK_BACKEND=x11 GSK_RENDERER="${GSK_RENDERER:-cairo}" GTK_A11Y="${GTK_A11Y:-none}"
# The app needs no desktop portal here, so GTK is told not to ask the bus to start one.
export GDK_DEBUG="${GDK_DEBUG:-no-portals}"
export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
# The app's data folder for this run. SAFFRON_DATA_HOME names one to reuse, to launch again on the same data.
export XDG_DATA_HOME="${SAFFRON_DATA_HOME:-$OUT/data}"
if [ "${PRIVATE_HOME:-}" = "1" ]; then
  # A home of its own as well, so nothing the app or a keyring writes can land in the real one.
  export HOME="$OUT/home" XDG_CONFIG_HOME="$OUT/home/.config" XDG_CACHE_HOME="$OUT/home/.cache" XDG_RUNTIME_DIR="$OUT/rt"
  mkdir -p "$HOME" "$XDG_RUNTIME_DIR" && chmod 700 "$XDG_RUNTIME_DIR" || fail "cannot create the private home"
fi

KEYRING_PID=""
if [ "${KEYRING:-}" = "1" ]; then
  # A throwaway gnome-keyring on this run's private bus, unlocked and empty. Never the user's keyring.
  [ "${PRIVATE_HOME:-}" = "1" ] || fail "KEYRING=1 needs PRIVATE_HOME=1"
  case "${DBUS_SESSION_BUS_ADDRESS:-}" in ""|*"/run/user/"*) fail "refusing to start a keyring: this is not a private bus" ;; esac
  command -v gnome-keyring-daemon > /dev/null || fail "gnome-keyring-daemon is not installed"
  printf 'throwaway-keyring-password' | gnome-keyring-daemon --unlock --foreground --components=secrets --control-directory="$OUT/rt/keyring" > "$OUT/keyring.log" 2>&1 &
  KEYRING_PID=$!
  for _ in $(seq 20); do busctl --user status org.freedesktop.secrets > /dev/null 2>&1 && break; sleep 0.5; done
fi

if [ -n "${ROOT_COLOUR:-}" ]; then
  xsetroot -solid "$ROOT_COLOUR" || fail "xsetroot failed"
fi

WM_PID=""
if [ -n "${WM:-}" ]; then
  "$WM" > "$OUT/wm.log" 2>&1 &
  WM_PID=$!
  sleep 2
fi

BEFORE_PID=""
if [ -n "${BEFORE_APP:-}" ]; then
  exec {BEFORE_FD}< <(OUT="$OUT" exec bash -c "$BEFORE_APP")
  BEFORE_PID=$!
  read -r -t 30 -u "$BEFORE_FD" _ || fail "BEFORE_APP did not say that it is ready"
fi

"$APP" --fidelity-out "$OUT" "$@" > "$OUT/app.log" 2>&1 &
APP_PID=$!

STATUS=0
if [ "${NO_HOOKS:-}" = "1" ]; then
  # A build without the fidelity hooks (Release) writes no dump and no ready file: give it time to draw.
  for _ in $(seq 1 50); do
    if ! kill -0 "$APP_PID" 2> /dev/null; then break; fi
    sleep 0.1
  done
  if kill -0 "$APP_PID" 2> /dev/null; then : > "$OUT/ready"; fi
fi
for _ in $(seq 1 300); do
  if [ -e "$OUT/ready" ]; then break; fi
  if ! kill -0 "$APP_PID" 2> /dev/null; then break; fi
  sleep 0.1
done

if [ -e "$OUT/ready" ]; then
  if [ -n "${AFTER_READY:-}" ]; then
    APP_PID="$APP_PID" OUT="$OUT" bash -c "$AFTER_READY" || STATUS=1
  fi
  if xwd -root -silent | ffmpeg -loglevel error -y -f xwd_pipe -i - "$OUT/screen.png" && [ -s "$OUT/screen.png" ]; then
    :
  else
    echo "run-headless: screen capture failed" >&2
    STATUS=1
  fi
else
  echo "run-headless: the app did not write $OUT/ready within 30 s (see $OUT/app.log)" >&2
  STATUS=1
fi

kill "$APP_PID" 2> /dev/null
wait "$APP_PID" 2> /dev/null
if [ -n "$BEFORE_PID" ]; then
  kill "$BEFORE_PID" 2> /dev/null
fi
if [ -n "$KEYRING_PID" ]; then
  kill "$KEYRING_PID" 2> /dev/null
  wait "$KEYRING_PID" 2> /dev/null
fi
if [ -n "$WM_PID" ]; then
  kill "$WM_PID" 2> /dev/null
  wait "$WM_PID" 2> /dev/null
fi
exit "$STATUS"
