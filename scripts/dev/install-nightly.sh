#!/usr/bin/env bash
# Sets up the nightly run (scripts/dev/nightly.sh) as a systemd user timer at 02:30 local time.
#
#   scripts/dev/install-nightly.sh
#
# Writes ${XDG_CONFIG_HOME:-~/.config}/systemd/user/saffron-nightly.service and saffron-nightly.timer, then enables and
# starts the timer. The service runs nightly.sh from this checkout; nightly.sh itself clones main and runs the checks in
# the clone, so this checkout is never built or changed. The PATH and DOTNET_ROOT of the shell that runs this are written
# into the service, so it finds dotnet, node, gh and the claude CLI. A missed night (the machine off at 02:30) is not run
# later. Remove it with scripts/dev/uninstall-nightly.sh.
set -u

fail() { echo "install-nightly: $*" >&2; exit 1; }

HERE="$(dirname "$(readlink -f "$0")")"
UNITS="${XDG_CONFIG_HOME:-$HOME/.config}/systemd/user"
command -v systemctl > /dev/null || fail "systemctl is not installed"
for tool in dotnet node gh claude; do
  command -v "$tool" > /dev/null || fail "$tool is not on PATH"
done
mkdir -p "$UNITS" || fail "cannot create $UNITS"

cat > "$UNITS/saffron-nightly.service" << EOF
# Written by scripts/dev/install-nightly.sh; removed by uninstall-nightly.sh.
[Unit]
Description=Saffron nightly checks on a clean clone of main

[Service]
Type=oneshot
Environment=PATH=$PATH
Environment=DOTNET_ROOT=${DOTNET_ROOT:-$HOME/.dotnet}
ExecStart=$HERE/nightly.sh
Nice=10
EOF

cat > "$UNITS/saffron-nightly.timer" << EOF
# Written by scripts/dev/install-nightly.sh; removed by uninstall-nightly.sh.
[Unit]
Description=Saffron nightly checks at 02:30

[Timer]
OnCalendar=*-*-* 02:30:00
Persistent=false

[Install]
WantedBy=timers.target
EOF

systemctl --user daemon-reload || fail "systemctl daemon-reload failed"
systemctl --user enable --now saffron-nightly.timer || fail "the timer could not be enabled"
systemctl --user list-timers saffron-nightly.timer --no-pager
