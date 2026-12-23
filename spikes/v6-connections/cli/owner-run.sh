#!/usr/bin/env bash
# V6, what only a signed-in turn shows: whether the API itself takes a 128-character tool name, odd schemas the CLI lets
# through, and 100 tools. Six small haiku turns, in throwaway folders with a fresh CLAUDE_CONFIG_DIR; ~/.claude is not
# used. The token goes to the CLI's environment only and is not printed.
#   export CLAUDE_CODE_OAUTH_TOKEN=...   # from `claude setup-token`
#   spikes/v6-connections/cli/owner-run.sh
set -eu
[ -n "${CLAUDE_CODE_OAUTH_TOKEN:-}" ] || { echo "NOT RUN: CLAUDE_CODE_OAUTH_TOKEN is not set"; exit 1; }
V6_CLI="$(readlink -f "$(command -v claude)")"; export V6_CLI
exec python3 -I -u "$(dirname "$(readlink -f "$0")")/probe.py" owner
