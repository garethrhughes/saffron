#!/usr/bin/env bash
# Removes the nightly timer scripts/dev/install-nightly.sh set up. The logs in ~/.local/state/saffron-nightly are kept.
#
#   scripts/dev/uninstall-nightly.sh
set -u

UNITS="${XDG_CONFIG_HOME:-$HOME/.config}/systemd/user"
systemctl --user disable --now saffron-nightly.timer 2> /dev/null
systemctl --user stop saffron-nightly.service 2> /dev/null
for unit in saffron-nightly.timer saffron-nightly.service; do
  if [ -f "$UNITS/$unit" ]; then
    if grep -q "scripts/dev/install-nightly.sh" "$UNITS/$unit"; then
      rm -f "$UNITS/$unit" && echo "removed $unit"
    else
      echo "uninstall-nightly: $UNITS/$unit was not written by install-nightly.sh; left alone" >&2
    fi
  fi
done
systemctl --user daemon-reload
exit 0
