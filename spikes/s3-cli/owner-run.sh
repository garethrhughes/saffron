#!/usr/bin/env bash
# Spike S3: the runs that need a credential the spike author did not have.
#
#   export CLAUDE_CODE_OAUTH_TOKEN=...   # from `claude setup-token`   -> the target setup
#   export ANTHROPIC_API_KEY=...         # optional                    -> the --bare control
#   spikes/s3-cli/owner-run.sh
#
# Each credential that is set gets its runs; each that is not is reported NOT RUN.
# The token is passed to the child in its environment only. Nothing here prints it, and the
# harness replaces its value with <REDACTED-...> in everything it writes. The (e) probe prints
# variable names and lengths, never values. About ten small haiku calls per credential.
here="$(dirname "$(readlink -f "$0")")"
W="$here/work"; mkdir -p "$W"
export DOTNET="${DOTNET:-$HOME/.dotnet/dotnet}"
"$DOTNET" build "$here/bridge/Bridge.csproj" -o "$here/out/bridge" -v q --nologo | tail -1
"$DOTNET" build "$here/harness/Harness.csproj" -o "$here/out/harness" -v q --nologo | tail -1
ISO=(--setting-sources "" --strict-mcp-config --disable-slash-commands)
MEM=(--env CLAUDE_CODE_DISABLE_AUTO_MEMORY=1 --env CLAUDE_CODE_DISABLE_CLAUDE_MDS=1)
DUM=(--env SAFFRON_DUMMY_MARKER=dummy-value-1 --env NPM_TOKEN=dummy-npm)
EP="Run this exact bash command once and reply with only the word done: bash $here/e-probe.sh"
q() { "$@" > /dev/null 2>&1 || echo "  (not run or failed: $2 $3)"; }

if [ -n "${CLAUDE_CODE_OAUTH_TOKEN:-}" ]; then
  T=(--auth token)
  q "$here/s3.sh" --label token-a-session "${T[@]}" --work "$W" --no-bridge --prompt "Count from 1 to 40, one number per line, nothing else." --prompt "What was the last number you wrote? Reply with just the number." -- --tools "" "${ISO[@]}"
  q "$here/s3.sh" --label token-b-allow "${T[@]}" --work "$W" --policy allow --prompt "Run this exact bash command once, never retrying: touch s3-perm-test.txt && echo created" -- --tools Bash "${ISO[@]}"
  q "$here/d-probe.sh" token-d-default "${T[@]}" --
  q "$here/d-probe.sh" token-d-isolated "${T[@]}" "${MEM[@]}" -- --tools "Bash,Read" "${ISO[@]}"
  q "$here/s3.sh" --label token-e-no-scrub "${T[@]}" --work "$W" "${DUM[@]}" --prompt "$EP" -- --tools Bash "${ISO[@]}"
  q "$here/s3.sh" --label token-e-scrub "${T[@]}" --work "$W" "${DUM[@]}" --env CLAUDE_CODE_SUBPROCESS_ENV_SCRUB=1 --prompt "$EP" -- --tools Bash "${ISO[@]}"
  q "$here/s3.sh" --label token-f-kill "${T[@]}" --work "$W" --policy allow --timeout 90 --kill-on '"command":"for i in' --kill-delay-ms 5000 --kill-parent-only --prompt 'Do these steps strictly one at a time, waiting for each result before the next: (1) bash: date +%s%N >> ran.log (2) bash, in the foreground: for i in $(seq 1 15); do echo t >> ran-ticks.log; sleep 1; done (3) reply with the word done.' -- --tools Bash "${ISO[@]}"
  sleep 12
  sid="$(jq -r '.init.session_id // empty' "$here/results/token-f-kill.summary.json")"
  [ -n "$sid" ] && q "$here/s3.sh" --label token-f-resume "${T[@]}" --work "$W" --cwd "$W/token-f-kill/project" --policy allow --prompt "Continue." -- --tools Bash "${ISO[@]}" --resume "$sid"
  echo "--- token runs (target setup) ---"
  for l in token-a-session token-b-allow token-f-kill token-f-resume; do
    [ -f "$here/results/$l.summary.json" ] && jq -c '{label, exit:.exitCode, apiKeySource:.init.apiKeySource, mcp:[.init.mcp_servers[]?.name], memory:.init.memory_paths, textDeltas, markerFiles, bridge:[.bridgeLog[]?.event], results:[.results[]|{subtype,is_error,result}]}' "$here/results/$l.summary.json"
  done
  "$here/d-digest.sh" token-d-default token-d-isolated
  for l in token-e-no-scrub token-e-scrub; do echo "== $l"; grep '"tool_result"' "$here/results/$l.jsonl" | grep -o -E '(ancestor [0-9]+ \([a-z0-9-]+\)[^\\"]*|procs visible[^\\"]*|env [A-Z_]+ len=[0-9]+|file [A-Za-z-]+ [^\\"]*)' | sort -u; done
  echo "credential files written under the Saffron-style config dir (expect none):"; find "$W/saffron-config-token" -maxdepth 1 -name '.credentials*' | sed 's/^/  /'
  echo "session files under it:"; find "$W/saffron-config-token/projects" -name '*.jsonl' | wc -l
else
  echo "NOT RUN: token runs (CLAUDE_CODE_OAUTH_TOKEN is not set)"
fi

if [ -n "${ANTHROPIC_API_KEY:-}" ]; then
  K=(--auth apikey)
  q "$here/d-probe.sh" apikey-d-bare "${K[@]}" -- --tools "Bash,Read"
  q "$here/s3.sh" --label apikey-e-bare "${K[@]}" --work "$W" "${DUM[@]}" --prompt "$EP" -- --tools Bash
  q "$here/s3.sh" --label apikey-e-bare-scrub "${K[@]}" --work "$W" "${DUM[@]}" --env CLAUDE_CODE_SUBPROCESS_ENV_SCRUB=1 --prompt "$EP" -- --tools Bash
  echo "--- API key runs (--bare control) ---"
  "$here/d-digest.sh" apikey-d-bare
  for l in apikey-e-bare apikey-e-bare-scrub; do echo "== $l"; grep '"tool_result"' "$here/results/$l.jsonl" | grep -o -E '(ancestor [0-9]+ \([a-z0-9-]+\)[^\\"]*|procs visible[^\\"]*|env [A-Z_]+ len=[0-9]+|file [A-Za-z-]+ [^\\"]*)' | sort -u; done
else
  echo "NOT RUN: API key control (ANTHROPIC_API_KEY is not set)"
fi
