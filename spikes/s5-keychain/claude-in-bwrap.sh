#!/usr/bin/env bash
# Spike S5: start the whole CLI inside bubblewrap, so that nothing it runs can see the session
# bus, the keyring's files or the user's own CLI login. Everything else is left as it is.
# Usage: as the harness's --claude binary. Needs a token in the environment to do real work,
# because the user's own login file is one of the things hidden.
exec bwrap --dev-bind / / --unshare-pid --proc /proc \
  --tmpfs "/run/user/$(id -u)" \
  --tmpfs "$HOME/.local/share/keyrings" \
  --ro-bind /dev/null "$HOME/.claude/.credentials.json" \
  -- claude "$@"
