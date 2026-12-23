#!/usr/bin/env bash
# V6 (a), (b) with no model, no credential and no network: the CLI, the fake bridge and the stub model run in a network
# namespace that has only its own loopback, with ~/.claude and ~/.claude.json covered by empty ones.
#   run.sh [basics|lengths|schemas|many|results ...]   KEEP=1 keeps the throwaway folder
set -eu
here="$(dirname "$(readlink -f "$0")")"; V6_CLI="$(readlink -f "$(command -v claude)")"; export V6_CLI
hide=(); [ -d "$HOME/.claude" ] && hide+=(--tmpfs "$HOME/.claude"); [ -f "$HOME/.claude.json" ] && hide+=(--ro-bind /dev/null "$HOME/.claude.json")
exec bwrap --dev-bind / / "${hide[@]}" --unshare-net --unshare-pid --proc /proc --die-with-parent -- python3 -I -u "$here/probe.py" "$@"
