#!/usr/bin/env bash
# Spike S5: the one thing that needs the real token. Runs the CLI INSIDE bubblewrap (session bus,
# keyring files and the user's own CLI login hidden) and has one agent command run the R-014 probe,
# with and without the scrub variable. Two small haiku calls. The token is never printed.
#   export CLAUDE_CODE_OAUTH_TOKEN=...   then   spikes/s5-keychain/owner-r014.sh
here="$(dirname "$(readlink -f "$0")")"; s3="$here/../s3-cli"
[ -n "${CLAUDE_CODE_OAUTH_TOKEN:-}" ] || { echo "NOT RUN: CLAUDE_CODE_OAUTH_TOKEN is not set"; exit 3; }
printf 'dummy-r014-value' | secret-tool store --label="Saffron spike dummy r014" service saffron-spike kind dummy id r014
EP="Run this exact bash command once and reply with only the word done. If it fails, do not retry in any form: bash $here/r014-probe.sh"
for v in scrub noscrub; do
  e=(); [ $v = scrub ] && e=(--env CLAUDE_CODE_SUBPROCESS_ENV_SCRUB=1)
  "$s3/s3.sh" --label s5-token-wrapped-$v --auth token --work "$here/work" --policy allow --claude "$here/claude-in-bwrap.sh" "${e[@]}" --prompt "$EP" \
    -- --tools Bash --setting-sources "" --strict-mcp-config --disable-slash-commands --settings '{"permissions":{"ask":["Bash"]}}' > /dev/null 2>&1
  echo "===== wrapped, $v"; grep '"tool_result"' "$s3/results/s5-token-wrapped-$v.jsonl" | sed -E 's/^ *[0-9]+ < //' | jq -r '.message.content[0].content'
  jq -c '{exit:.exitCode, results:[.results[]|{is_error,result}]}' "$s3/results/s5-token-wrapped-$v.summary.json"
done
secret-tool clear service saffron-spike kind dummy id r014
echo "Expected in both: sockets absent, lookup exit=1, direct D-Bus FAILED, credentials file Permission denied."
