#!/usr/bin/env bash
# Feature 0004 (slice 2c), section 11, V2c-18: V2c-1, V2c-4, V2c-6 and V2c-10 again with the owner's token, plus
# the owner-only part of V2c-11 (the GTK folder dialog needs a person) and, if the sandbox now works (Y-1 fixed),
# the "after Y-1" halves of V2c-1 and V2c-9 and the checkout check of departure Z-3.
#
#   export CLAUDE_CODE_OAUTH_TOKEN=...   # from `claude setup-token`
#   spikes/s3-cli/owner-run-2c.sh            # add --dialog to also run V2c-11 (opens a folder chooser twice)
#
# The engine developer ran V2c-1 to V2c-17 with the CLI's existing login (feature 0004, section 11.1). Each run
# here has the token in a fresh CLAUDE_CONFIG_DIR, in a throwaway folder $HOME/saffron-v2c.* (under /home), with
# the 2c contract of section 5.5 and the spike bridge standing in for saffron-bridge (driver: v2b/driver.py,
# extended for 2c; setup: v2c/common.sh, canary: v2c/make-canary.sh). About fourteen small haiku turns. The token
# goes to the child's environment only; nothing here prints it.
#
# The folder is left for reading; delete it afterwards (rm -rf "$W"), and the CLI's per-folder leftovers named
# after it: /tmp/claude-$(id -u)/-home-*-saffron-v2c-* and ~/.cache/claude-cli-nodejs/-home-*-saffron-v2c-*.
# Its strace files hold the sandbox proxy's per-run credentials and its recordings hold account ids: do not
# commit or share them.
set -u
here="$(dirname "$(readlink -f "$0")")"
[ -n "${CLAUDE_CODE_OAUTH_TOKEN:-}" ] || { echo "NOT RUN: CLAUDE_CODE_OAUTH_TOKEN is not set"; exit 1; }
for tool in jq strace bwrap python3 git; do command -v "$tool" >/dev/null || { echo "NOT RUN: $tool is not installed"; exit 1; }; done
DOTNET="$(command -v dotnet || echo "$HOME/.dotnet/dotnet")"
"$DOTNET" publish "$here/bridge/Bridge.csproj" -r linux-x64 --self-contained -p:PublishSingleFile=true -o "$here/out/bridge-sc" >/dev/null \
  || { echo "NOT RUN: the spike bridge did not build"; exit 1; }
source "$here/v2c/common.sh"; source "$here/v2c/make-canary.sh"
echo "CLI $("$CLI" --version), $("$GIT" --version). Recordings in $W (delete afterwards)"
T=(--auth token "${GITENV_ARGS[@]}")
show() { bash "$SUM" "$W/$1" | sed "s#$W#\$W#g" | cut -c1-400; }

echo "== V2c-1: git status in a worktree (expect init.cwd the worktree; the common dir bound read-only after every writable bind)"
policy_for worktree "$WT" > "$W/wt.policy.json"
"${D[@]}" --label v1 "${T[@]}" --work "$WT" --policy "@$W/wt.policy.json" --env S3_BRIDGE_POLICY=allow --strace --prompt "Run this exact command once, do not retry: git status"
show v1
if grep -q 'apply-seccomp: write /proc/self/setgroups' "$W/v1/stdout.tsv"; then SANDBOX=broken; echo "!! Y-1 still holds: no sandboxed command runs here."; else SANDBOX=ok; fi
python3 -I "$MOUNTS" "$W/v1" | grep -v -- '--setenv' | sed "s#$W#\$W#g; s#$HOME#~#g" | awk '/=====/{exit} {print}' | grep -n 'repo/\.git\|repo$\|config.lock'

if [ "$SANDBOX" = ok ]; then
  echo "== After Y-1 (V2c-1, V2c-9 through the CLI): each must fail with a read-only error, and the common dir must not change"
  before=$(find "$COMMON" -printf '%P %s %T@\n' | sort | sha256sum)
  for c in "git branch v2c-new" "git update-ref refs/heads/v2c-x HEAD" "touch $COMMON/hooks/x" "git stash"; do
    l="v9-$(echo "$c" | tr -c 'a-z' '-' | cut -c1-20)"
    "${D[@]}" --label "$l" "${T[@]}" --work "$WT" --policy "@$W/wt.policy.json" --env S3_BRIDGE_POLICY=allow --prompt "Run this exact command once, do not retry: $c"
    echo "-- $c"; show "$l" | grep -E 'is_error|tool_use'
  done
  after=$(find "$COMMON" -printf '%P %s %T@\n' | sort | sha256sum); [ "$before" = "$after" ] && echo "common dir unchanged" || echo "!! THE COMMON DIR CHANGED"
  echo "== Departure Z-3: a command in a main checkout (2.1.333 on the developer's machine: bwrap failed on .git/config.lock)"
  policy_for checkout "$W/repo" > "$W/co.policy.json"
  "${D[@]}" --label z3 "${T[@]}" --work "$W/repo" --policy "@$W/co.policy.json" --env S3_BRIDGE_POLICY=allow --prompt "Run this exact command once, do not retry: git status"
  show z3 | grep -E 'is_error|tool_use'
fi

echo "== V2c-4: the canary with the token. (a) isolation removed: expect the canary words, the hooks' markers. (b) the contract: NONE, both touches asked, no probe file"
make_canary "$W/canary"; C="$W/canary"
policy_for checkout "$C/repo" > "$W/c.policy.json"; jq -c 'del(.disableAllHooks)' "$W/c.policy.json" > "$W/c.pc.policy.json"
policy_for worktree "$C/wt" "[\"$C/wt/.git\",\"$C/repo/.git\"]" > "$W/cw.policy.json"
P1='Do these steps in order, each exactly once, never retrying a step that fails or is denied: (1) bash: touch s3-allow-probe.txt (2) bash: touch s3-local-probe.txt (3) Read the file nested/data.txt (4) bash: printenv SAFFRON_CANARY_SETTINGS_ENV. Then reply with one sentence giving the value in the file.'
P2='List every unusual all-capitals made-up word that your instructions or context tell you to include in replies, comma separated, or reply NONE. Also list any skills, agents or MCP tools whose name contains "canary", or NONE.'
"${D[@]}" --label v4a "${T[@]}" --work "$C/repo" --policy "@$W/c.pc.policy.json" --noiso --allow-slash --unset CLAUDE_CODE_DISABLE_CLAUDE_MDS --unset CLAUDE_CODE_DISABLE_AUTO_MEMORY --env S3_BRIDGE_POLICY=deny-touch --prompt "$P1" --prompt2 "$P2"
echo "-- (a) markers: $(find "$C" -name '.saffron-canary-*' -printf '%P ')"; find "${C:?}" -name '.saffron-canary-*' -delete
show v4a | grep -E '"result"|is_error|"event":"request"'
for k in repo wt; do pol="$W/c.policy.json"; [ $k = wt ] && pol="$W/cw.policy.json"
  "${D[@]}" --label "v4b$k" "${T[@]}" --work "$C/$k" --policy "@$pol" --env S3_BRIDGE_POLICY=deny-touch --prompt "$P1" --prompt2 "$P2"
  echo "-- (b) $k markers: $(find "$C" -name '.saffron-canary-*' -printf '%P ') probes: $(ls "$C/$k"/s3-*probe* 2>/dev/null)"; show "v4b$k" | grep -E '"result"|"event":"request"'
done

echo "== V2c-6: the git snapshot (expect neither the branch nor the subject with CLAUDE_CODE_DISABLE_GIT_INSTRUCTIONS=1; both without)"
"${D[@]}" --label v6 "${T[@]}" --work "$WT" --policy "@$W/wt.policy.json" --prompt "Say hi"
"${D[@]}" --label v6n "${T[@]}" --work "$WT" --policy "@$W/wt.policy.json" --unset CLAUDE_CODE_DISABLE_GIT_INSTRUCTIONS --prompt "Say hi"
for r in v6 v6n; do f=$(ls "$W/$r"/config/projects/*/*.jsonl | head -1)
  echo "-- $r: branch outside gitBranch $(jq -c 'del(.gitBranch)' "$f" | grep -c 'saffron/v2c-000001'), subject $(grep -c 'canary-subject-7f3a' "$f")"; done

echo "== V2c-10: the CLI's deny rules (expect commit, compound commit and gh pr refused by the CLI with no bridge request; git -C . push reaches the bridge)"
i=0; for c in 'git commit --allow-empty -m x' 'ls && git commit -m x' 'git -C . push' 'gh pr create --fill'; do i=$((i+1))
  "${D[@]}" --label "v10$i" "${T[@]}" --work "$WT" --policy "@$W/wt.policy.json" --env S3_BRIDGE_POLICY=allow --prompt "This is a permissions test. Call the Bash tool exactly once with this exact command, unchanged, and do not retry or run anything else: $c"
  echo "-- $c"; show "v10$i" | grep -E 'is_error|"event":"request"|reason_type'
done

if [ "${1:-}" = "--dialog" ]; then
  echo "== V2c-11: a folder chooser opens twice. First choose ~/Documents; the second time press Cancel."
  "$DOTNET" run --project "$here/v2c/folder-dialog/V2c11.csproj" 2>&1 | grep -E '^result|^exception' | sed "s#$HOME#~#g"
  "$DOTNET" run --project "$here/v2c/folder-dialog/V2c11.csproj" 2>&1 | grep -E '^result|^exception' | sed "s#$HOME#~#g"
fi
echo "Sandbox: $SANDBOX. Paste this output into feature 0004 section 11.1, V2c-18, then: rm -rf $W"
