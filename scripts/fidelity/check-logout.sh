#!/usr/bin/env bash
# A logout of KDE Plasma on Wayland, end to end (feature 0045, AC-5): a real ksmserver is told that the session ends, then a real KWin to close every window: the two calls plasma-shutdown makes, in its order. With a program in the user's
# shell, the window must go without a question then; closed by KWin while nobody logs out, as by the user, it must stay and ask.
#
#   scripts/fidelity/check-logout.sh <empty out-dir> [Debug]
#
# No desktop is logged out: all of it runs in a bubblewrap sandbox with a process namespace, a home, a /run and a /tmp of its own, no network, no system bus and a private session bus, so nothing in
# it can reach the session it is run from. A local check, not a CI job. Needs: bwrap, dbus-run-session, kwin_wayland, ksmserver (Plasma 6), Xvfb, gdbus.
set -u

fail() { echo "check-logout: $*" >&2; exit 1; }

HERE="$(dirname "$(readlink -f "$0")")"
REPO="$(readlink -f "$HERE/../..")"

if [ "${SAFFRON_LOGOUT_INNER:-}" != "1" ]; then
  [ $# -ge 1 ] || fail "usage: check-logout.sh <empty out-dir> [Debug]"
  for tool in bwrap dbus-run-session kwin_wayland ksmserver Xvfb gdbus; do command -v "$tool" > /dev/null || fail "$tool is not installed"; done
  mkdir -p "$1" || fail "cannot create $1"
  OUT="$(readlink -f "$1")"
  [ -z "$(ls -A "$OUT")" ] || fail "$OUT is not empty"
  APP="$REPO/src/Saffron.App.Linux/bin/${2:-Debug}/net11.0/Saffron"
  [ -x "$APP" ] || fail "$APP is not built"
  DOTNET="$(readlink -f "${DOTNET_ROOT:-$HOME/.dotnet}")"
  BINDS=(--ro-bind / / --dev /dev --proc /proc --tmpfs /run --tmpfs /tmp --tmpfs /var/tmp --tmpfs "$HOME" --ro-bind "$REPO" "$REPO" --bind "$OUT" "$OUT")
  [ -d "$DOTNET" ] && BINDS+=(--ro-bind "$DOTNET" "$DOTNET")
  STATUS=0
  # A logout ends the session, so each case has one of its own.
  for CASE in idle unasked asked; do
    mkdir "$OUT/$CASE"
    bwrap "${BINDS[@]}" --unshare-all --die-with-parent --new-session --clearenv \
      --setenv PATH /usr/bin:/bin --setenv LANG C.UTF-8 --setenv HOME /tmp/home --setenv XDG_RUNTIME_DIR /tmp/rt --setenv DOTNET_ROOT "$DOTNET" \
      --setenv DBUS_SYSTEM_BUS_ADDRESS unix:path=/tmp/none --setenv SAFFRON_LOGOUT_INNER 1 --setenv OUT "$OUT/$CASE" --setenv CASE "$CASE" --setenv APP "$APP" --chdir /tmp \
      -- bash -c 'mkdir -p "$HOME" "$XDG_RUNTIME_DIR" && chmod 700 "$XDG_RUNTIME_DIR" && exec dbus-run-session --config-file="$1" -- "$2"' _ "$HERE/private-bus.conf" "$HERE/check-logout.sh" 2> "$OUT/$CASE/session.log" || { STATUS=1; echo "FAIL $CASE (see $OUT/$CASE)"; }
  done
  exit "$STATUS"
fi

# In here is nothing of the desktop's: said once more before anything is asked to log out.
case "${DBUS_SESSION_BUS_ADDRESS:-}" in ""|*/run/user/*) fail "this is not a private bus" ;; esac
[ ! -e /run/user ] && [ ! -e /run/dbus ] || fail "the desktop's own buses are in sight"

STATUS=0
ok() { echo "ok   $1"; }
bad() { echo "FAIL $1"; STATUS=1; }
# until_true <tenths of a second> <command...>
until_true() { local left=$1; shift; while ! "$@" > /dev/null 2>&1; do left=$((left - 1)); [ "$left" -gt 0 ] || return 1; sleep 0.1; done; }

export QT_QPA_PLATFORM=wayland KWIN_COMPOSE=Q LIBGL_ALWAYS_SOFTWARE=1
env -u QT_QPA_PLATFORM kwin_wayland --virtual --width 1600 --height 1000 --socket saffron-logout --no-lockscreen --no-global-shortcuts > "$OUT/kwin.log" 2>&1 &
until_true 200 test -S "$XDG_RUNTIME_DIR/saffron-logout" || fail "kwin_wayland did not start (see $OUT/kwin.log)"
export WAYLAND_DISPLAY=saffron-logout GDK_BACKEND=wayland GSK_RENDERER=cairo GTK_A11Y=none GDK_DEBUG=no-portals
until_true 100 gdbus introspect --session --dest org.kde.KWin --object-path /Session || fail "KWin's session interface isn't there"
# ksmserver is an X program, whatever the desktop: it has a display of its own here.
mkdir -p /tmp/.X11-unix /tmp/.ICE-unix
Xvfb :77 -screen 0 640x480x24 -nolisten tcp -extension GLX > "$OUT/xvfb.log" 2>&1 &
until_true 100 test -S /tmp/.X11-unix/X77 || fail "Xvfb did not start (see $OUT/xvfb.log)"
env -u WAYLAND_DISPLAY DISPLAY=:77 QT_QPA_PLATFORM=xcb ksmserver --no-lockscreen > "$OUT/ksmserver.log" 2>&1 &
is_ending() { gdbus call --session --dest org.kde.ksmserver --object-path /KSMServer --method org.kde.KSMServerInterface.isShuttingDown; }
until_true 200 is_ending || fail "ksmserver did not start (see $OUT/ksmserver.log)"

FIXTURE=shell-page-busy
[ "$CASE" != idle ] || FIXTURE=shell-page
"$APP" --fidelity-out "$OUT" --fidelity-fixture "$FIXTURE" --theme dark > "$OUT/app.log" 2>&1 &
APP_PID=$!
runs() { [ -d "/proc/$APP_PID" ] && [ "$(sed 's/.*) //' "/proc/$APP_PID/stat" | cut -c1)" != Z ]; }
gone() { ! runs; }
until_true 400 test -e "$OUT/ready" || fail "the app did not start (see $OUT/app.log)"

if [ "$CASE" != unasked ]; then
  # As its × does; nobody logs out. The question it opens is still open when the logout comes.
  echo 'workspace.windowList().forEach(window => { if (window.normalWindow) window.closeWindow(); });' > /tmp/close.js
  gdbus call --session --dest org.kde.KWin --object-path /Scripting --method org.kde.kwin.Scripting.loadScript /tmp/close.js close > "$OUT/close" 2>&1 \
    && gdbus call --session --dest org.kde.KWin --object-path /Scripting --method org.kde.kwin.Scripting.start >> "$OUT/close" 2>&1 || fail "KWin runs no script: $(cat "$OUT/close")"
  if [ "$CASE" = idle ]; then
    if until_true 150 gone; then ok "closed with nothing running in a shell, the window goes"; else bad "closed with nothing running in a shell, the window stays"; fi
    exit "$STATUS"
  fi
  if until_true 40 gone; then bad "closed while nobody logs out, the window went without a question"; else ok "closed while nobody logs out, the window stays and asks"; fi
fi

ending="$(gdbus call --session --timeout 40 --dest org.kde.ksmserver --object-path /KSMServer --method org.kde.KSMServerInterface.closeSession 2>&1)"
case "$ending" in *true*) ;; *) fail "ksmserver did not begin the logout: $ending" ;; esac
BEGAN=$(date +%s%N)
gdbus call --session --timeout 20 --dest org.kde.KWin --object-path /Session --method org.kde.KWin.Session.closeWaylandWindows > "$OUT/logout" 2>&1
TOOK=$(( ($(date +%s%N) - BEGAN) / 1000000 ))
if grep -q true "$OUT/logout"; then ok "$CASE: every window is closed and the logout goes on ($TOOK ms)"; else bad "$CASE: the logout was held up: $(cat "$OUT/logout")"; fi
if until_true 150 gone; then ok "$CASE: and Saffron ends"; else bad "$CASE: and Saffron does not end"; fi
exit "$STATUS"
