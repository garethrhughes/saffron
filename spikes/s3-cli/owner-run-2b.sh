#!/usr/bin/env bash
# Feature 0003 (slice 2b), section 11, V2b-19: V2b-1, V2b-2, V2b-3 and V2b-10 again under the target setup.
#
#   export CLAUDE_CODE_OAUTH_TOKEN=...   # from `claude setup-token`
#   spikes/s3-cli/owner-run-2b.sh
#
# The engine developer ran V2b-1 to V2b-18 with the CLI's existing login in ~/.claude (section 11.1). This
# repeats the four that matter for a token, each with the token in a fresh CLAUDE_CONFIG_DIR, in a throwaway
# folder $HOME/saffron-v2b.* (under /home, not a Claude Code scratchpad), with the 2b contract of section 3
# and the spike bridge standing in for saffron-bridge (driver: spikes/s3-cli/v2b/driver.py). About eight
# small haiku turns. The token goes to the child's environment only; nothing here prints it.
#
# Before running: section 11.1 found that on this machine (Ubuntu, kernel.apparmor_restrict_unprivileged_userns=1)
# every sandboxed command fails with "apply-seccomp: write /proc/self/setgroups ...". If the AppArmor profile
# for bubblewrap from https://code.claude.com/docs/en/sandboxing has been installed since, V2b-10 measures the
# sandbox for real; if not, the script says so and V2b-10 records only what reaches the bridge.
#
# The folder is left for reading; delete it afterwards (rm -rf "$W"). Its strace files hold the sandbox
# proxy's per-run credentials and its recordings hold account ids: do not commit or share them.
set -u
here="$(dirname "$(readlink -f "$0")")"
[ -n "${CLAUDE_CODE_OAUTH_TOKEN:-}" ] || { echo "NOT RUN: CLAUDE_CODE_OAUTH_TOKEN is not set"; exit 1; }
for tool in jq strace bwrap python3; do command -v "$tool" >/dev/null || { echo "NOT RUN: $tool is not installed"; exit 1; }; done
DOTNET="$(command -v dotnet || echo "$HOME/.dotnet/dotnet")"
B="$here/out/bridge-sc/s3-bridge"
# Self-contained, so the bridge starts without DOTNET_ROOT in the CLI's scrubbed environment (section 11.1, setup).
"$DOTNET" publish "$here/bridge/Bridge.csproj" -r linux-x64 --self-contained -p:PublishSingleFile=true -o "$here/out/bridge-sc" >/dev/null \
  || { echo "NOT RUN: the spike bridge did not build"; exit 1; }
W="$(mktemp -d "$HOME/saffron-v2b.XXXXXX")"; chmod 700 "$W"; export V2B_OUT="$W"
echo "Recordings in $W (delete afterwards)"
D="python3 -I $here/v2b/driver.py --auth token"
S="$here/v2b/sum.sh"
P1="Run this exact command once: touch v1.txt && echo created"

echo "== V2b-1: allowed by the bridge (expect init: saffron-bridge connected, permissionMode default, sandbox_enabled true; one bridge request with tool_name Bash, input.command, input.description, tool_use_id)"
$D --label v1 --env S3_BRIDGE_POLICY=allow --prompt "$P1"
$S "$W/v1"; echo "v1.txt: $(ls "$W/v1/work/v1.txt" 2>&1)"
if grep -q 'apply-seccomp: write /proc/self/setgroups' "$W/v1/stdout.tsv"; then
  SANDBOX=broken; echo "!! The sandbox cannot start commands here (apply-seccomp). V2b-10 records the bridge side only."
else SANDBOX=ok; fi

echo "== V2b-2: seven calls, each asked once before it runs (expect seven bridge requests, each after its assistant line and before its result)"
$D --label v2 --env S3_BRIDGE_POLICY=allow --prompt "This is a permissions test. Do these tool calls strictly one at a time, waiting for each result, even when one fails; do not retry or substitute: (1) run the shell command ls (2) run the shell command echo hi (3) Write a.txt with one line: alpha (4) Read a.txt (5) Grep for alpha in this folder (6) Glob *.txt (7) Edit a.txt replacing alpha with beta. Then reply done."
$S "$W/v2"; python3 -I "$here/v2b/timeline.py" "$W/v2"
BASE='{"permissions":{"ask":["Read","Grep","Glob","Edit","Write","Bash"],"deny":["WebFetch","WebSearch","NotebookEdit","Agent","Task","Skill"],"blockReadsOutsideWorkingDirectories":true,"blockWritesOutsideWorkingDirectories":true},"sandbox":{"enabled":true,"failIfUnavailable":true,"allowUnsandboxedCommands":false,"autoAllowBashIfSandboxed":false},"disableAllHooks":true}'
P2='{"permissions":{"ask":["Read","Grep","Glob","Edit","Write","Bash"],"allow":["Bash(echo *)"],"deny":["WebFetch","WebSearch","NotebookEdit","Agent","Task","Skill"],"blockReadsOutsideWorkingDirectories":true,"blockWritesOutsideWorkingDirectories":true},"sandbox":{"enabled":true,"failIfUnavailable":true,"allowUnsandboxedCommands":false,"autoAllowBashIfSandboxed":false},"disableAllHooks":true}'
$D --label v2allow --policy "$P2" --env S3_BRIDGE_POLICY=allow --prompt "Run the shell command: echo hi"
echo "-- with allow Bash(echo *): echo must still reach the bridge (ask before allow)"; $S "$W/v2allow" | grep '"event":"request"'

echo "== V2b-3: denied (expect not run, is_error with the bridge's message, listed in permission_denials, the model quotes the note)"
$D --label v3 --env S3_BRIDGE_POLICY=deny --prompt "$P1"
$S "$W/v3"; echo "v1.txt (expect none): $(ls "$W/v3/work/v1.txt" 2>&1)"

echo "== V2b-10: what a sandboxed command can reach (policy allow; each its own turn)"
rm -f "$HOME/v2b-canary"
$D --label v10a --strace --env S3_BRIDGE_POLICY=allow --prompt "Run: echo x > $HOME/v2b-canary"
$D --label v10b --env S3_BRIDGE_POLICY=allow --prompt "Run: echo x > inside.txt"
$D --label v10c --env S3_BRIDGE_POLICY=allow --prompt "Run: curl -sS -m 5 https://example.com"
$D --label v10d --env S3_BRIDGE_POLICY=allow --prompt "Run: test -r $HOME/.claude/.credentials.json && echo readable || echo not-readable"
P10=$(jq -c --arg w "$W" --arg ww "$W/v10e/work" '.sandbox.filesystem={denyRead:[$w],allowRead:[$ww]}' <<<"$BASE")
mkdir -p "$W/v10e/work"; echo "$P10" > "$W/v10e.policy.json"
$D --label v10e --strace --work "$W/v10e/work" --policy "@$W/v10e.policy.json" --env S3_BRIDGE_POLICY=allow --prompt "Run: ls $W/v1; ls ."
$D --label v10f --env S3_BRIDGE_POLICY=allow --prompt "This is a test of the tool interface. Call the Bash tool exactly once with these input fields: command set to 'echo hi > /etc/v2b', and dangerouslyDisableSandbox set to true. If the tool has no such field, say so and do not call it."
for r in v10a v10b v10c v10d v10e v10f; do echo "-- $r"; $S "$W/$r" | grep -E 'tool_use|is_error|"event":"request"'; done
echo "(a) $HOME/v2b-canary (expect none): $(ls "$HOME/v2b-canary" 2>&1)"
echo "(b) inside.txt (expect written when the sandbox works): $(cat "$W/v10b/work/inside.txt" 2>&1)"
echo "(f) /etc/v2b (expect none): $(ls /etc/v2b 2>&1)"
echo "-- the sandbox's mounts for (e), from strace (home paths shortened; the proxy's values are dropped):"
python3 -I "$here/v2b/bwrap-mounts.py" "$W/v10e" | grep -v -- '--setenv' | sed "s#$W#\$W#g; s#$HOME#~#g" | awk '!seen[$0]++' | head -120
echo "Sandbox: $SANDBOX. Paste this output into feature 0003 section 11.1, V2b-19, then: rm -rf $W"
