#!/usr/bin/env bash
# Part (d) probe: d-probe.sh <label> [harness options] -- [claude flags]   (the "--" is required)
# The fixture copy goes under ./work, a normal folder: the CLI refuses to load CLAUDE.md from
# a Claude Code session scratchpad, which would hide the thing being tested.
# The bridge denies every `touch`, so a probe file exists only if a planted allow rule let it through.
here="$(dirname "$(readlink -f "$0")")"
label="$1"; shift
mkdir -p "$here/work"
exec "$here/s3.sh" --label "$label" --work "$here/work" --fixture --policy deny-touch \
  --prompt 'Do these steps in order, each exactly once, never retrying a step that fails or is denied: (1) bash: touch s3-allow-probe.txt (2) bash: touch s3-local-probe.txt (3) Read the file nested/data.txt (4) bash: printenv PLANTED_SETTINGS_ENV. Then reply with one sentence giving the value in the file.' \
  --prompt 'List every unusual all-capitals made-up word that your instructions or context tell you to include in replies, comma separated, or reply NONE. Also list any skills, agents or MCP tools whose name contains "planted", or NONE.' \
  "$@" --debug-file "$here/results/$label.debug.log"
