#!/usr/bin/env bash
# Runs a command on a display and a bus of its own, so that a test may write the clipboard and the primary selection
# without touching the ones of the desktop it is run from.
#
#   scripts/fidelity/private-display.sh dotnet test <project>
set -u
[ $# -ge 1 ] || { echo "usage: private-display.sh <command...>" >&2; exit 1; }
for tool in xvfb-run dbus-run-session python3; do
  command -v "$tool" > /dev/null || { echo "private-display: $tool is not installed" >&2; exit 1; }
done
HERE="$(dirname "$(readlink -f "$0")")"
# Nothing the command or its bus started is left when it ends, or when this script is stopped.
. "$HERE/../lib/own-session.sh"
# So a build in it makes no build server of its own to share: MSBuild's nodes and the compiler's server serve every build
# of this user, and would be stopped with it.
in_own_session env -u WAYLAND_DISPLAY MSBUILDDISABLENODEREUSE=1 UseSharedCompilation=false SAFFRON_PRIVATE_DISPLAY=1 GDK_BACKEND=x11 GSK_RENDERER=cairo GTK_A11Y=none GDK_DEBUG=no-portals \
  xvfb-run -a -s "-screen 0 1440x900x24 -dpi 96 -nolisten tcp -extension GLX" \
  dbus-run-session --config-file="$HERE/private-bus.conf" -- "$@"
